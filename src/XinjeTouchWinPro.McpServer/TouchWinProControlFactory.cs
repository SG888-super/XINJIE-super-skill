using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace XinjeTouchWinPro.McpServer
{
    /// <summary>
    /// Builds 100% real native TouchWin Pro (TS series) controls in their authentic JSON schema,
    /// strictly matching Hmi.Units.Component.dll .NET types, native SvgProjectResourceItem flat vector skins,
    /// and native multi-language (StrLabelDT / StrStatusDT / MutiStyles / PFW260) bindings.
    /// Every control is a genuine native HMI widget, never a pasted picture.
    /// </summary>
    public static class TouchWinProControlFactory
    {
        // Modern architectural matte-flat vector skins (_a crisp flat rounded-rect, _b tactile pressed state)
        // Eliminates dated plastic bevels (button_18), pill aspect-ratio clipping (button_33), and heavy black bezels (data_17)
        public const string FlatButtonNormalSvg = @"Resource\Pic\Button\Flat\button_34_a.svg";
        public const string FlatButtonPressedSvg = @"Resource\Pic\Button\Flat\button_34_b.svg";
        public const string FlatPillNormalSvg = @"Resource\Pic\Button\Flat\button_34_a.svg";
        public const string FlatPillPressedSvg = @"Resource\Pic\Button\Flat\button_34_b.svg";
        public const string CircularLedNormalSvg = @"Resource\Pic\Button\Flat\button_25_a.svg";
        public const string CircularLedPressedSvg = @"Resource\Pic\Button\Flat\button_25_b.svg";
        public const string FlatDataBoxSvg = @"Resource\Pic\Data\data_11.svg";

        public static int ParseColorToWin32(string hexOrInt, int fallbackWin32)
        {
            if (string.IsNullOrWhiteSpace(hexOrInt)) return fallbackWin32;
            string s = hexOrInt.Trim();
            if (int.TryParse(s, out int rawInt)) return rawInt;
            if (s.StartsWith("#"))
            {
                string hex = s.Substring(1);
                if (hex.Length == 6 &&
                    byte.TryParse(hex.Substring(0, 2), NumberStyles.HexNumber, null, out byte r) &&
                    byte.TryParse(hex.Substring(2, 2), NumberStyles.HexNumber, null, out byte g) &&
                    byte.TryParse(hex.Substring(4, 2), NumberStyles.HexNumber, null, out byte b))
                {
                    // TouchWin Pro uses Win32 COLORREF: 0x00BBGGRR
                    return r | (g << 8) | (b << 16);
                }
            }
            var parts = s.Split(',');
            if (parts.Length == 3 &&
                byte.TryParse(parts[0].Trim(), out byte rr) &&
                byte.TryParse(parts[1].Trim(), out byte gg) &&
                byte.TryParse(parts[2].Trim(), out byte bb))
            {
                return rr | (gg << 8) | (bb << 16);
            }
            var named = Color.FromName(s);
            if (named.IsKnownColor)
                return named.R | (named.G << 8) | (named.B << 16);
            return fallbackWin32;
        }

        /// <summary>
        /// Maps alignment string or int to genuine Hmi.Project.Enums.Alignments:
        /// Middle_Center=0, Top_Center=1, Bottom_Center=2, Middle_Left=4, Top_Left=5, Bottom_Left=6, Middle_Right=8, Top_Right=9, Bottom_Right=10.
        /// </summary>
        public static int ParseAlign(JToken tok, int fallback = 0)
        {
            if (tok == null || tok.Type == JTokenType.Null) return fallback;
            if (tok.Type == JTokenType.Integer) return tok.Value<int>();
            string s = tok.ToString().Trim().ToLowerInvariant();
            return s switch
            {
                "center" or "middle_center" => 0,
                "top_center" => 1,
                "bottom_center" => 2,
                "left" or "middle_left" => 4,
                "top_left" => 5,
                "bottom_left" => 6,
                "right" or "middle_right" => 8,
                "top_right" => 9,
                "bottom_right" => 10,
                _ => int.TryParse(s, out int n) ? n : fallback
            };
        }

        public static Color Win32ToColor(int win32)
        {
            int r = win32 & 0xFF;
            int g = (win32 >> 8) & 0xFF;
            int b = (win32 >> 16) & 0xFF;
            return Color.FromArgb(255, r, g, b);
        }

        public static string Win32ToHex(int win32)
        {
            var c = Win32ToColor(win32);
            return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        }

        public static string Win32ToRgbString(int win32)
        {
            var c = Win32ToColor(win32);
            return $"{c.R}, {c.G}, {c.B}";
        }

        public static (string RegName, int Addr) ParsePlcAddress(string addrStr)
        {
            if (string.IsNullOrWhiteSpace(addrStr)) return (null, 0);
            var m = Regex.Match(addrStr.Trim().ToUpperInvariant(), @"^([A-Z]+)(\d+)$");
            if (!m.Success) throw new ArgumentException($"Invalid Xinje PLC register address: '{addrStr}' (expected e.g. D100, HD20, M10, X0, Y0).");
            return (m.Groups[1].Value, int.Parse(m.Groups[2].Value));
        }

        /// <summary>
        /// Registers a built-in TouchWin Pro SVG vector skin into Resource\OriginalFiles\<sha1>.xof
        /// and returns an authentic SvgProjectResourceItem reference with custom FillLayer tint color.
        /// </summary>
        public static JObject MakeSvgResourceRef(
            string twProDir, string workDir, string relSvgPath,
            int width, int height,
            int fillColorWin32, bool useFill = true,
            int? gridColorWin32 = null, bool useGrid = false)
        {
            string fullSvgPath = Path.Combine(twProDir, relSvgPath);
            if (!File.Exists(fullSvgPath))
            {
                return new JObject { ["KeyVal"] = "", ["Item"] = null, ["Addr"] = "0" };
            }

            byte[] svgBytes = File.ReadAllBytes(fullSvgPath);
            string sha1Hex;
            using (var sha1 = SHA1.Create())
                sha1Hex = BitConverter.ToString(sha1.ComputeHash(svgBytes)).Replace("-", "").ToLowerInvariant();

            if (!string.IsNullOrWhiteSpace(workDir))
            {
                string origDir = Path.Combine(workDir, "Resource", "OriginalFiles");
                Directory.CreateDirectory(origDir);
                string xofPath = Path.Combine(origDir, sha1Hex + ".xof");
                if (!File.Exists(xofPath))
                {
                    var xofObj = new JObject
                    {
                        ["$type"] = "Hmi.Project.Units.Resource.OriginalFile, Hmi.Project",
                        ["RefCount"] = 0,
                        ["Path"] = relSvgPath,
                        ["Hash"] = sha1Hex,
                        ["FileData"] = new JObject
                        {
                            ["$type"] = "System.Byte[], mscorlib",
                            ["$value"] = Convert.ToBase64String(svgBytes)
                        }
                    };
                    File.WriteAllText(xofPath, xofObj.ToString(Formatting.None), new UTF8Encoding(false));
                }
            }

            string guid = Guid.NewGuid().ToString();
            string beginColor = Win32ToRgbString(fillColorWin32);

            JToken gridLayer = null;
            if (gridColorWin32.HasValue)
            {
                gridLayer = new JObject
                {
                    ["IsFillUsed"] = useGrid,
                    ["LayerName"] = "边框",
                    ["FillStyle"] = 0,
                    ["Gradient"] = 0,
                    ["BeginColor"] = Win32ToRgbString(gridColorWin32.Value),
                    ["EndColor"] = "White"
                };
            }

            return new JObject
            {
                ["KeyVal"] = guid,
                ["Item"] = new JObject
                {
                    ["$type"] = "Hmi.Project.Units.Resource.SvgProjectResourceItem",
                    ["RefCount"] = 0,
                    ["OnCompile"] = false,
                    ["Width"] = width,
                    ["Height"] = height,
                    ["Dep"] = 0,
                    ["ImageConfig"] = new JObject
                    {
                        ["Size"] = $"{width}, {height}",
                        ["RotateAngle"] = 0,
                        ["Path"] = relSvgPath,
                        ["FillLayer"] = new JObject
                        {
                            ["FillStyle"] = 0,
                            ["Gradient"] = 0,
                            ["BeginColor"] = beginColor,
                            ["EndColor"] = beginColor,
                            ["Pattern"] = 0,
                            ["PatternColor"] = "Black",
                            ["IsFillUsed"] = useFill,
                            ["LayerName"] = "填充"
                        },
                        ["GridLayer"] = gridLayer
                    },
                    ["FileHash"] = sha1Hex,
                    ["Key"] = guid,
                    ["Type"] = 7,
                    ["IsShare"] = false
                },
                ["Addr"] = "0"
            };
        }

        public static JObject MakeNullVarRef()
        {
            return new JObject
            {
                ["VarID"] = new JObject { ["VID"] = 2147483647, ["IsNull"] = true },
                ["VarInfo"] = null,
                ["UsedWindowNumber"] = -1,
                ["UsedCtrlName"] = ""
            };
        }

        public static JObject MakePlcVarRef(
            string ctrlName, int ctrlIdx, int vid,
            int devId, int dbId, int staNo, int regType, int addr,
            bool isBool, int dataType, int wordBytes)
        {
            return new JObject
            {
                ["VarID"] = new JObject { ["VID"] = vid, ["IsNull"] = false },
                ["VarInfo"] = new JObject
                {
                    ["IsAllowCompile"] = true,
                    ["IsAllowFraming"] = true,
                    ["OffsetDataVar"] = null,
                    ["CtrlName"] = ctrlName,
                    ["Data"] = 0,
                    ["TypeClass"] = null,
                    ["Ranges"] = null,
                    ["HasLabelReplaced"] = false,
                    ["OffsetVarID"] = new JObject { ["VID"] = 2147483647, ["IsNull"] = true },
                    ["RawAddr"] = 0,
                    ["AllowOffset"] = true,
                    ["CtrlIdx"] = ctrlIdx,
                    ["UsedLabelName"] = "",
                    ["UsedLabelType"] = 0,
                    ["OffSetLevel"] = -1,
                    ["CodeSysType"] = 0,
                    ["CodesysCount"] = 0,
                    ["UsedWinNo"] = null,
                    ["LHBytes"] = 0,
                    ["OriDataType"] = 0,
                    ["IsBool"] = isBool,
                    ["DevId"] = devId,
                    ["DBId"] = dbId,
                    ["StaNo"] = staNo,
                    ["RegType"] = regType,
                    ["Addr"] = addr,
                    ["Addr2"] = -1,
                    ["Count"] = wordBytes,
                    ["DataType"] = dataType,
                    ["DataFmt"] = 3,
                    ["LabelType"] = 0,
                    ["OffsetLevel"] = -1,
                    ["BaseTypeLen"] = -1,
                    ["ReadWriteLen"] = wordBytes
                },
                ["UsedWindowNumber"] = -1,
                ["UsedCtrlName"] = ""
            };
        }

        public static JObject MakeDefaultPerm()
        {
            return new JObject
            {
                ["IsOperatecfm"] = false,
                ["WaitTime"] = 1,
                ["IsKeydelay"] = false,
                ["DelayTime"] = 1,
                ["IsShowVerity"] = false,
                ["DisPlayMode"] = 1,
                ["ShowVID"] = MakeNullVarRef(),
                ["ShowVIDState"] = 0,
                ["IsEnableVerity"] = false,
                ["EnableVID"] = MakeNullVarRef(),
                ["EnableVIDState"] = 0,
                ["UseDisableIcon"] = false,
                ["DisableIconRef"] = new JObject { ["KeyVal"] = "", ["Item"] = null, ["Addr"] = "0" },
                ["Align"] = 0,
                ["QuitLimit"] = false,
                ["IsPopwin"] = false,
                ["IsHideElement"] = false,
                ["LimitRegion"] = 0,
                ["Mode"] = 1
            };
        }

        public static JObject MakeTextStyle(string fontName, double fontSize, int colorWin32, int align = 0)
        {
            double sz = fontSize > 0 ? fontSize : 14.0;
            return new JObject
            {
                ["MutiStyles"] = null,
                ["Alpha"] = 255,
                ["Align"] = align,
                ["RowGap"] = 0,
                ["Colors"] = colorWin32,
                ["Fonts"] = new JObject
                {
                    ["Name"] = string.IsNullOrWhiteSpace(fontName) ? "微软雅黑" : fontName,
                    ["Size"] = sz,
                    ["MaxSize"] = sz,
                    ["AutoSize"] = false,
                    ["IsFontFixed"] = true
                }
            };
        }

        /// <summary>
        /// Builds a TextStyle with 8-slot MutiStyles where slot 0 = Chinese and slot 1 = English.
        /// Slots 2..7 default to compact enFontSize so no unused slot can ever trigger CacuMinSize stretch.
        /// </summary>
        public static JObject MakeMultiLangTextStyle(
            string zhFontName, double zhFontSize,
            string enFontName, double enFontSize,
            int colorWin32, int align = 0)
        {
            var baseStyle = MakeTextStyle(zhFontName, zhFontSize, colorWin32, align);
            double safeEn = enFontSize > 0 ? enFontSize : Math.Max(8.5, zhFontSize - 1.5);
            string enFn = string.IsNullOrWhiteSpace(enFontName) ? "Segoe UI" : enFontName;
            var mutis = new JArray();
            for (int i = 0; i < 8; i++)
            {
                string fn = i == 0 ? zhFontName : enFn;
                double fs = i == 0 ? zhFontSize : safeEn;
                mutis.Add(MakeTextStyle(fn, fs, colorWin32, align));
            }
            baseStyle["MutiStyles"] = mutis;
            return baseStyle;
        }

        /// <summary>
        /// Registers a PNG/JPG/SVG image natively into TouchWin Pro's Resource\ProjectFilesImage and Resource\OriginalFiles\<sha1>.xof
        /// and returns a genuine GGifPicControl shape (PicFormat: 1=PNG, 2=JPG, 3=SVG).
        /// </summary>
        public static (string Sha1, string WorkImgPath, int PicFormat) RegisterProjectImage(string workDir, string sourceImagePath, string fileName)
        {
            byte[] imgBytes = File.ReadAllBytes(sourceImagePath);
            string sha1Hex;
            using (var sha1 = SHA1.Create())
                sha1Hex = BitConverter.ToString(sha1.ComputeHash(imgBytes)).Replace("-", "").ToLowerInvariant();

            string ext = (Path.GetExtension(fileName) ?? ".png").ToLowerInvariant();
            int picFmt = ext == ".gif" ? 0 : (ext == ".bmp" ? 2 : (ext == ".svg" ? 3 : (ext == ".jpg" || ext == ".jpeg" ? 4 : 1)));

            string projImgDir = Path.Combine(workDir, "Resource", "ProjectFilesImage");
            Directory.CreateDirectory(projImgDir);
            string workImgPath = Path.Combine(projImgDir, fileName);
            File.WriteAllBytes(workImgPath, imgBytes);

            string origDir = Path.Combine(workDir, "Resource", "OriginalFiles");
            Directory.CreateDirectory(origDir);
            string xofPath = Path.Combine(origDir, sha1Hex + ".xof");
            if (!File.Exists(xofPath))
            {
                var xofObj = new JObject
                {
                    ["$type"] = "Hmi.Project.Units.Resource.OriginalFile, Hmi.Project",
                    ["RefCount"] = 0,
                    ["Path"] = @"Resource\ProjectFilesImage\" + fileName,
                    ["Hash"] = sha1Hex,
                    ["FileData"] = new JObject
                    {
                        ["$type"] = "System.Byte[], mscorlib",
                        ["$value"] = Convert.ToBase64String(imgBytes)
                    }
                };
                File.WriteAllText(xofPath, xofObj.ToString(Formatting.None), new UTF8Encoding(false));
            }
            return (sha1Hex, workImgPath, picFmt);
        }

        public static JObject CreateImageControl(
            string workDir, int winId, string ctrlName, int order, int ctrlIdx,
            int cx, int cy, int w, int h, string sourceImagePath, string fileName)
        {
            var (sha1Hex, workImgPath, picFmt) = RegisterProjectImage(workDir, sourceImagePath, fileName);
            string guid = Guid.NewGuid().ToString();
            var nullImgInfo = new JObject
            {
                ["ResIdRef"] = new JObject { ["KeyVal"] = null, ["Item"] = null, ["Addr"] = "0" },
                ["UseRotate"] = false,
                ["RotateAngle"] = 0,
                ["UseFadeout"] = false,
                ["FadeoutPecent"] = 50,
                ["FadeoutColor"] = 16777215,
                ["KeyVal"] = null
            };
            var gifRes = new JObject
            {
                ["KeyVal"] = guid,
                ["Item"] = new JObject
                {
                    ["$type"] = "Hmi.Project.Units.Resource.GifProjectResourceItem",
                    ["RefCount"] = 0,
                    ["OnCompile"] = false,
                    ["GifConfig"] = new JObject
                    {
                        ["GifPath"] = workImgPath,
                        ["PicFormat"] = picFmt,
                        ["LocationAndSize"] = $"{cx}, {cy}, {w}, {h}",
                        ["ImageInfo"] = nullImgInfo.DeepClone()
                    },
                    ["Width"] = 0,
                    ["Height"] = 0,
                    ["Dep"] = 0,
                    ["ImageConfig"] = new JObject
                    {
                        ["Size"] = "0, 0",
                        ["RotateAngle"] = 0,
                        ["Path"] = null,
                        ["FillLayer"] = new JObject
                        {
                            ["FillStyle"] = 0, ["Gradient"] = 0, ["BeginColor"] = "White", ["EndColor"] = "White",
                            ["Pattern"] = 0, ["PatternColor"] = "Black", ["IsFillUsed"] = false, ["LayerName"] = ""
                        },
                        ["GridLayer"] = null
                    },
                    ["FileHash"] = sha1Hex,
                    ["Key"] = guid,
                    ["Type"] = 7,
                    ["IsShare"] = false
                },
                ["Addr"] = "0"
            };

            return new JObject
            {
                ["$type"] = "Hmi.Units.Component.GraphicGifPic.GGifPicControl",
                ["FillColor"] = "WhiteSmoke",
                ["IsVisible"] = false,
                ["Property"] = new JObject
                {
                    ["$type"] = "Hmi.Units.Component.GraphicGifPic.GGifPicUnit, Hmi.Units.Component",
                    ["Position"] = $"{cx}, {cy}",
                    ["Size"] = $"{w}, {h}",
                    ["SupportOPMethod"] = 3,
                    ["RotateAngle"] = 0.0,
                    ["MirrorState"] = 0,
                    ["RotateCenter"] = null,
                    ["MinSize"] = "1, 1",
                    ["MaxSize"] = "0, 0",
                    ["IsOnlySquare"] = 0,
                    ["AttachPointList"] = null,
                    ["ApCalculatorList"] = null,
                    ["GifPath"] = workImgPath,
                    ["OriginRes"] = new JArray(),
                    ["UseFlashing"] = false,
                    ["UseCycle"] = false,
                    ["Frequency"] = 500.0,
                    ["ImageFmt"] = nullImgInfo,
                    ["ResIdRefs"] = new JArray { gifRes },
                    ["DelayTime"] = new JArray(),
                    ["OffX"] = MakeNullVarRef(),
                    ["OffY"] = MakeNullVarRef(),
                    ["Perm"] = MakeDefaultPerm(),
                    ["IsFix"] = false,
                    ["Width"] = w,
                    ["Height"] = h,
                    ["WinNo"] = winId,
                    ["CtrlName"] = ctrlName,
                    ["CtrlDescription"] = "",
                    ["CtrlTxtDesc"] = MakeTxtDesc(""),
                    ["X"] = cx,
                    ["Y"] = cy,
                    ["IsEnable"] = false,
                    ["IsRecord"] = false,
                    ["OutRectX"] = cx,
                    ["OutRectY"] = cy,
                    ["OutRectW"] = w,
                    ["OutRectH"] = h
                },
                ["Order"] = order,
                ["SupportResType"] = 0,
                ["CtrlIdx"] = ctrlIdx,
                ["IsInDeepCopy"] = false,
                ["IsFix"] = false,
                ["IsHide"] = false,
                ["IsNeedCompile"] = false,
                ["IsPublic"] = false,
                ["PublicId"] = -1,
                ["CallShapeName"] = null,
                ["DrawAction"] = null
            };
        }

        public static JObject MakeTxtDesc(params string[] texts)
        {
            var arr = new JArray(texts.Select(t => t ?? ""));
            return new JObject
            {
                ["Count"] = texts.Length,
                ["IsTextVisble"] = true,
                ["DefaultText"] = (JArray)arr.DeepClone(),
                ["ManualTxts"] = (JArray)arr.DeepClone(),
                ["TableNo"] = -1,
                ["RowNo"] = -1,
                ["TextName"] = "",
                ["TableName"] = "",
                ["LabelName"] = "",
                ["LabelStatusNo"] = 0,
                ["LabelStatusLangNo"] = 0,
                ["Id"] = -1,
                ["MutiRes"] = null
            };
        }

        private static JObject MakeDefaultNotifyItem()
        {
            return new JObject
            {
                ["BitNotices"] = new JObject
                {
                    ["State"] = -1,
                    ["Data"] = MakeNullVarRef()
                },
                ["WordNotices"] = new JObject
                {
                    ["Data"] = MakeNullVarRef(),
                    ["Val"] = 0.0
                }
            };
        }

        private static JObject MakeNumOrVar(double num)
        {
            return new JObject
            {
                ["ManualUsed"] = 0,
                ["Num"] = num,
                ["Txt"] = num.ToString("0", CultureInfo.InvariantCulture),
                ["VarIdRef"] = MakeNullVarRef()
            };
        }

        private static void PopulateBaseGeometry(JObject prop, int winNo, string ctrlName, int canvasX, int canvasY, int w, int h, string minSize = "16, 16")
        {
            prop["Position"] = $"{canvasX}, {canvasY}";
            prop["Size"] = $"{w}, {h}";
            prop["SupportOPMethod"] = 3;
            prop["RotateAngle"] = 0.0;
            prop["MirrorState"] = 0;
            prop["RotateCenter"] = null;
            prop["MinSize"] = minSize;
            prop["MaxSize"] = "0, 0";
            prop["IsOnlySquare"] = 0;
            prop["AttachPointList"] = null;
            prop["ApCalculatorList"] = null;
            prop["OffX"] = MakeNullVarRef();
            prop["OffY"] = MakeNullVarRef();
            prop["Perm"] = MakeDefaultPerm();
            prop["IsFix"] = false;
            prop["Width"] = w;
            prop["Height"] = h;
            prop["WinNo"] = winNo;
            prop["CtrlName"] = ctrlName;
            prop["CtrlDescription"] = "";
            prop["CtrlTxtDesc"] = MakeTxtDesc("");
            prop["X"] = canvasX;
            prop["Y"] = canvasY;
            prop["IsEnable"] = false;
            prop["IsRecord"] = false;
            prop["OutRectX"] = canvasX;
            prop["OutRectY"] = canvasY;
            prop["OutRectW"] = w;
            prop["OutRectH"] = h;
        }

        private static JObject WrapShape(string controlType, JObject prop, int order, int ctrlIdx, int? shapeType)
        {
            var obj = new JObject
            {
                ["$type"] = controlType,
                ["FillColor"] = "WhiteSmoke",
                ["IsVisible"] = false,
                ["Property"] = prop
            };
            if (shapeType.HasValue) obj["ShapeType"] = shapeType.Value;
            obj["Order"] = order;
            obj["SupportResType"] = 1;
            obj["CtrlIdx"] = ctrlIdx;
            obj["IsInDeepCopy"] = false;
            obj["IsFix"] = false;
            obj["IsHide"] = false;
            obj["IsNeedCompile"] = false;
            obj["IsPublic"] = false;
            obj["PublicId"] = -1;
            obj["CallShapeName"] = null;
            obj["DrawAction"] = null;
            return obj;
        }

        public static JObject CreateStaticText(
            int winNo, string ctrlName, int order, int ctrlIdx,
            int canvasX, int canvasY, int w, int h,
            string text, string fontName, double fontSize, int textColor, int align,
            bool useFill, int fillColor, bool useBorder, int borderColor, int borderWidth)
        {
            var prop = new JObject
            {
                ["$type"] = "Hmi.Units.Component.StaticString.StaticStringUnit, Hmi.Units.Component",
                ["Txt"] = MakeTxtDesc(text),
                ["Css"] = MakeTextStyle(fontName, fontSize, textColor, align),
                ["Border"] = new JObject
                {
                    ["IsBorder"] = useBorder,
                    ["Size"] = useBorder ? borderWidth : 0,
                    ["Style"] = 0,
                    ["Colors"] = borderColor,
                    ["Alpha"] = useBorder ? 255 : 0
                },
                ["IsFillColor"] = useFill,
                ["FillColor"] = fillColor
            };
            PopulateBaseGeometry(prop, winNo, ctrlName, canvasX, canvasY, w, h);
            return WrapShape("Hmi.Units.Component.StaticString.StaticStringControl", prop, order, ctrlIdx, shapeType: 2);
        }

        public static JObject CreateCardRect(
            int winNo, string ctrlName, int order, int ctrlIdx,
            int canvasX, int canvasY, int w, int h,
            int fillColor, bool useFill, int borderColor, int borderWidth, bool useBorder, int cornerRadius)
        {
            var prop = new JObject
            {
                ["$type"] = "Hmi.Units.Component.GraphicRect.GRectangle, Hmi.Units.Component",
                ["Line"] = new JObject
                {
                    ["Color"] = borderColor,
                    ["Weight"] = borderWidth,
                    ["Type"] = 0,
                    ["Alpha"] = 255
                },
                ["CirDiameter"] = Math.Max(0, cornerRadius),
                ["Fill"] = new JObject
                {
                    ["UseFillin"] = useFill,
                    ["BackColor"] = fillColor,
                    ["EndColor"] = 16777215,
                    ["Gradient"] = 0,
                    ["FillStyle"] = 0,
                    ["FadeoutPercent"] = 100,
                    ["FillinStyle"] = 0,
                    ["ColorFillinStyle"] = 0
                },
                ["UseLine"] = useBorder
            };
            PopulateBaseGeometry(prop, winNo, ctrlName, canvasX, canvasY, w, h, minSize: "2, 2");
            var shape = WrapShape("Hmi.Units.Component.GraphicRect.GRectangleControl", prop, order, ctrlIdx, shapeType: null);
            shape["isUpdateProperty"] = false;
            return shape;
        }

        public static JObject CreateDigitalControl(
            string twProDir, string workDir,
            int winNo, string ctrlName, int order, int ctrlIdx,
            int canvasX, int canvasY, int w, int h,
            JObject readVar, JObject writeVar, bool allowInput, int decimals, int totalDigits,
            string fontName, double fontSize, int textColor, int align,
            int fillColor, int borderColor, string fmtStr = "")
        {
            int act = Math.Max(4, Math.Min(10, totalDigits > 0 ? totalDigits : 6));
            int bct = Math.Max(0, Math.Min(act - 1, decimals));
            string actualFmt = !string.IsNullOrWhiteSpace(fmtStr)
                ? fmtStr
                : (bct > 0 ? new string('0', act - bct) + "." + new string('0', bct) : new string('0', act));

            var keyRef = MakeSvgResourceRef(
                twProDir, workDir, FlatDataBoxSvg,
                w, h, fillColor, useFill: true, gridColorWin32: borderColor, useGrid: true);

            var prop = new JObject
            {
                ["$type"] = "Hmi.Units.Component.Digital.DigitalUnit, Hmi.Units.Component",
                ["AllowInput"] = allowInput,
                ["IsRwDiff"] = false,
                ["WriteVar"] = allowInput ? (writeVar ?? MakeNullVarRef()) : MakeNullVarRef(),
                ["Sequence"] = new JObject
                {
                    ["CancelSequenceAfterCompleted"] = false,
                    ["SequenceId"] = -1,
                    ["GroupId"] = 0
                },
                ["KeyMethod"] = new JObject
                {
                    ["Method"] = 0,
                    ["KeypadVar"] = MakeNullVarRef(),
                    ["KeypadSrc"] = 0,
                    ["LimitValShown"] = false,
                    ["KeypadRes"] = new JObject
                    {
                        ["KeyPadIdx"] = 25010,
                        ["KeyPadPos"] = new JObject { ["X"] = 287, ["Y"] = 160 },
                        ["KeypadAlign"] = 0
                    }
                },
                ["SequenceGroups"] = null,
                ["IsInputConvertUsed"] = false,
                ["NovUpperSrcInput"] = null,
                ["NovLowerSrcInput"] = null,
                ["NovUpperResInput"] = null,
                ["NovLowerResInput"] = null,
                ["Notifies"] = new JArray { MakeDefaultNotifyItem(), MakeDefaultNotifyItem() },
                ["ReadVar"] = readVar ?? MakeNullVarRef(),
                ["PswMode"] = 0,
                ["IsFillZero"] = false,
                ["Accuracy"] = new JObject { ["Act"] = act, ["Bct"] = bct },
                ["IsWarnUpperUsed"] = false,
                ["WarnUpper"] = new JObject { ["VarIdRef"] = MakeNullVarRef(), ["Num"] = 99999999.0 },
                ["IsWarnLowerUsed"] = false,
                ["WarnLower"] = new JObject { ["VarIdRef"] = MakeNullVarRef(), ["Num"] = 0.0 },
                ["IsWarnStyleUsed"] = false,
                ["WarnStyleUpper"] = null,
                ["WarnStyleLower"] = null,
                ["IsConvertUsed"] = false,
                ["NovUpperSrc"] = null,
                ["NovLowerSrc"] = null,
                ["NovUpperRes"] = null,
                ["NovLowerRes"] = null,
                ["FmtStr"] = actualFmt,
                ["LineParam"] = new JObject { ["A"] = 1.0, ["B"] = 0.0 },
                ["TextStyle"] = MakeTextStyle(fontName, fontSize, textColor, align),
                ["Key"] = keyRef
            };
            PopulateBaseGeometry(prop, winNo, ctrlName, canvasX, canvasY, w, h, minSize: "72, 22");
            return WrapShape("Hmi.Units.Component.Digital.DigitalControl", prop, order, ctrlIdx, shapeType: 1);
        }

        public static JObject CreateBitButton(
            string twProDir, string workDir,
            int winNo, string ctrlName, int order, int ctrlIdx,
            int canvasX, int canvasY, int w, int h,
            JObject writeVar, int actionMode,
            string offText, string onText, string fontName, double fontSize, int textColor,
            int offFillColor, int onFillColor, bool pillStyle = false)
        {
            string svgA = pillStyle ? FlatPillNormalSvg : FlatButtonNormalSvg;
            string svgB = pillStyle ? FlatPillPressedSvg : FlatButtonPressedSvg;
            var keyOff = MakeSvgResourceRef(twProDir, workDir, svgA, w, h, offFillColor, useFill: true);
            var keyOn = MakeSvgResourceRef(twProDir, workDir, svgB, w, h, onFillColor, useFill: true);

            var prop = new JObject
            {
                ["$type"] = "Hmi.Units.Component.Keypad.KeypadUnit, Hmi.Units.Component",
                ["WriteVar"] = writeVar ?? MakeNullVarRef(),
                ["Action"] = actionMode,
                ["SoundRes"] = new JObject { ["KeyVal"] = null, ["Item"] = null, ["Addr"] = "0" },
                ["SoundPath"] = "",
                ["Keys"] = new JArray { keyOff, keyOn },
                ["Txt"] = MakeTxtDesc(offText ?? "按钮", onText ?? offText ?? "按钮"),
                ["Css"] = new JArray
                {
                    MakeTextStyle(fontName, fontSize, textColor, 0),
                    MakeTextStyle(fontName, fontSize, textColor, 0)
                },
                ["IsFuncExist"] = new JArray(false, false),
                ["PressFuncs"] = new JArray(),
                ["ReleaseFuncs"] = new JArray()
            };
            PopulateBaseGeometry(prop, winNo, ctrlName, canvasX, canvasY, w, h, minSize: "60, 32");
            return WrapShape("Hmi.Units.Component.Keypad.KeypadControl", prop, order, ctrlIdx, shapeType: null);
        }

        public static JObject CreatePilotLamp(
            string twProDir, string workDir,
            int winNo, string ctrlName, int order, int ctrlIdx,
            int canvasX, int canvasY, int w, int h,
            JObject statusVar, JObject writeVar, bool allowOperate, int actionMode,
            string offText, string onText, string fontName, double fontSize,
            int offTextColor, int onTextColor, int offFillColor, int onFillColor, bool pillStyle = true)
        {
            string svgA = pillStyle ? FlatPillNormalSvg : FlatButtonNormalSvg;
            string svgB = pillStyle ? FlatPillPressedSvg : FlatButtonPressedSvg;
            var keyOff = MakeSvgResourceRef(twProDir, workDir, svgA, w, h, offFillColor, useFill: true);
            var keyOn = MakeSvgResourceRef(twProDir, workDir, svgB, w, h, onFillColor, useFill: true);

            var prop = new JObject
            {
                ["$type"] = "Hmi.Units.Component.PilotLampCommon.PilotLampCommonUnit, Hmi.Units.Component",
                ["IsAllowOperate"] = allowOperate,
                ["Action"] = actionMode,
                ["Logic"] = 1,
                ["Flash"] = 0,
                ["Speed"] = -1,
                ["IsRWDiff"] = writeVar != null && statusVar != null,
                ["StatusVar"] = statusVar ?? MakeNullVarRef(),
                ["StatusCnt"] = 2,
                ["StatusKeys"] = new JArray { keyOff, keyOn },
                ["Txt"] = MakeTxtDesc(offText ?? "状态0", onText ?? "状态1"),
                ["Csses"] = new JArray
                {
                    MakeTextStyle(fontName, fontSize, offTextColor, 0),
                    MakeTextStyle(fontName, fontSize, onTextColor, 0)
                },
                ["SoundRes"] = new JObject { ["KeyVal"] = null, ["Item"] = null, ["Addr"] = "0" },
                ["SoundPath"] = "",
                ["IsFuncExist"] = new JArray(false, false),
                ["PressFuncs"] = new JArray(),
                ["ReleaseFuncs"] = new JArray(),
                ["WriteVar"] = writeVar ?? MakeNullVarRef()
            };
            PopulateBaseGeometry(prop, winNo, ctrlName, canvasX, canvasY, w, h, minSize: "40, 30");
            return WrapShape("Hmi.Units.Component.PilotLampCommon.PilotLampCommonControl", prop, order, ctrlIdx, shapeType: 4);
        }

        public static JObject CreateScreenJumpButton(
            string twProDir, string workDir,
            int winNo, string ctrlName, int order, int ctrlIdx,
            int canvasX, int canvasY, int w, int h,
            int targetWinNo, string labelText, string fontName, double fontSize,
            int textColor, int fillColor, int pressedFillColor, bool pillStyle = false)
        {
            string svgA = pillStyle ? FlatPillNormalSvg : FlatButtonNormalSvg;
            string svgB = pillStyle ? FlatPillPressedSvg : FlatButtonPressedSvg;
            var keyNormal = MakeSvgResourceRef(twProDir, workDir, svgA, w, h, fillColor, useFill: true);
            var keyPressed = MakeSvgResourceRef(twProDir, workDir, svgB, w, h, pressedFillColor, useFill: true);

            var pressAction = new JObject
            {
                ["$type"] = "Hmi.Units.Component.FunctionKey.SwitchScreenKeyFunc",
                ["PromptNoPerm"] = false,
                ["PermRange"] = 0,
                ["Action"] = 2,
                ["WinNo"] = targetWinNo,
                ["PswUsed"] = false,
                ["Func"] = 4,
                ["Name"] = "SwitchScreen"
            };
            return CreateFunctionKeyCore(winNo, ctrlName, order, ctrlIdx, canvasX, canvasY, w, h,
                labelText ?? $"画面{targetWinNo}", fontName, fontSize, textColor, keyNormal, keyPressed, pressAction);
        }

        /// <summary>
        /// Creates a native TouchWin Pro FunctionKeyControl that switches system language by writing
        /// targetLangIndex (0 = Chinese, 1 = English) into native system register PFW260 (LanguageSwitchVarId).
        /// </summary>
        public static JObject CreateLanguageSwitchButton(
            string twProDir, string workDir,
            int winNo, string ctrlName, int order, int ctrlIdx,
            int canvasX, int canvasY, int w, int h,
            int targetLangIndex, string labelText, string fontName, double fontSize,
            int textColor, int fillColor, int pressedFillColor, bool pillStyle = true)
        {
            string svgA = pillStyle ? FlatPillNormalSvg : FlatButtonNormalSvg;
            string svgB = pillStyle ? FlatPillPressedSvg : FlatButtonPressedSvg;
            var keyNormal = MakeSvgResourceRef(twProDir, workDir, svgA, w, h, fillColor, useFill: true);
            var keyPressed = MakeSvgResourceRef(twProDir, workDir, svgB, w, h, pressedFillColor, useFill: true);

            var langVarRef = new JObject
            {
                ["VarID"] = new JObject { ["VID"] = 2147483647, ["IsNull"] = true },
                ["VarInfo"] = new JObject
                {
                    ["IsAllowCompile"] = true,
                    ["IsAllowFraming"] = true,
                    ["OffsetDataVar"] = null,
                    ["CtrlName"] = ctrlName,
                    ["Data"] = 0,
                    ["TypeClass"] = null,
                    ["Ranges"] = null,
                    ["HasLabelReplaced"] = false,
                    ["OffsetVarID"] = new JObject { ["VID"] = 2147483647, ["IsNull"] = true },
                    ["RawAddr"] = 0,
                    ["AllowOffset"] = true,
                    ["CtrlIdx"] = ctrlIdx,
                    ["UsedLabelName"] = "语言切换",
                    ["UsedLabelType"] = 2,
                    ["OffSetLevel"] = -1,
                    ["CodeSysType"] = 0,
                    ["CodesysCount"] = 0,
                    ["UsedWinNo"] = null,
                    ["LHBytes"] = 0,
                    ["OriDataType"] = 0,
                    ["IsBool"] = false,
                    ["DevId"] = 0,
                    ["DBId"] = 0,
                    ["StaNo"] = 0,
                    ["RegType"] = 5,
                    ["Addr"] = 260,
                    ["Addr2"] = -1,
                    ["Count"] = 2,
                    ["DataType"] = 4,
                    ["DataFmt"] = 3,
                    ["LabelType"] = 0,
                    ["OffsetLevel"] = -1,
                    ["BaseTypeLen"] = -1,
                    ["ReadWriteLen"] = -1
                },
                ["UsedWindowNumber"] = -1,
                ["UsedCtrlName"] = ""
            };

            var pressAction = new JObject
            {
                ["$type"] = "Hmi.Units.Component.FunctionKey.SetDataKeyFunc",
                ["PromptNoPerm"] = false,
                ["PermRange"] = 0,
                ["Opt"] = 0, // Set constant value
                ["Value"] = MakeNumOrVar(targetLangIndex),
                ["Increase"] = MakeNumOrVar(1),
                ["UpperLmt"] = MakeNumOrVar(15),
                ["LowerLmt"] = MakeNumOrVar(0),
                ["Loop"] = false,
                ["Rate"] = 100.0,
                ["WriteVarIdRef"] = langVarRef,
                ["Func"] = 1,
                ["Name"] = "SetData"
            };

            return CreateFunctionKeyCore(winNo, ctrlName, order, ctrlIdx, canvasX, canvasY, w, h,
                labelText ?? (targetLangIndex == 0 ? "中文" : "EN"), fontName, fontSize, textColor, keyNormal, keyPressed, pressAction);
        }

        private static JObject CreateFunctionKeyCore(
            int winNo, string ctrlName, int order, int ctrlIdx,
            int canvasX, int canvasY, int w, int h,
            string labelText, string fontName, double fontSize, int textColor,
            JObject keyNormal, JObject keyPressed, JObject pressAction)
        {
            var prop = new JObject
            {
                ["$type"] = "Hmi.Units.Component.FunctionKey.FunctionKeyUnit, Hmi.Units.Component",
                ["Txt"] = MakeTxtDesc(labelText, labelText),
                ["Csses"] = new JArray
                {
                    MakeTextStyle(fontName, fontSize, textColor, 0),
                    MakeTextStyle(fontName, fontSize, textColor, 0)
                },
                ["Keys"] = new JArray { keyNormal, keyPressed },
                ["PressStates"] = new JArray { pressAction },
                ["ReleaseStates"] = new JArray(),
                ["OperationMode"] = 0,
                ["IsShow"] = false,
                ["ShowInfo"] = new JObject
                {
                    ["CtrlName"] = ctrlName,
                    ["WinNo"] = winNo,
                    ["StatusVar"] = MakeNullVarRef(),
                    ["Logic"] = 1,
                    ["Flash"] = 0,
                    ["Speed"] = -1.0
                },
                ["IsMultiShow"] = false,
                ["MultiShowInfo"] = null,
                ["KeyRes"] = new JObject
                {
                    ["BindingKey"] = -1,
                    ["CombineUsed"] = false,
                    ["CombineKey"] = -1
                },
                ["SoundRes"] = new JObject { ["KeyVal"] = null, ["Item"] = null, ["Addr"] = "0" },
                ["SoundPath"] = ""
            };
            PopulateBaseGeometry(prop, winNo, ctrlName, canvasX, canvasY, w, h, minSize: "52, 26");
            return WrapShape("Hmi.Units.Component.FunctionKey.FunctionKeyControl", prop, order, ctrlIdx, shapeType: 3);
        }

        /// <summary>
        /// Creates a 100% genuine native TouchWin Pro AlarmDisPlayControl (real-time or historical alarm table)
        /// matching Hmi.Units.Component.Alarm.AlarmDisPlay.AlarmDisPlayUint.
        /// alarmMode: 0 = Real-time Alarm (实时报警), 1 = Historical Alarm (历史报警).
        /// </summary>
        public static JObject CreateAlarmDisplay(
            int winNo, string ctrlName, int order, int ctrlIdx,
            int canvasX, int canvasY, int w, int h,
            string titleText, int groupFrom = 0, int groupTo = 254, int alarmMode = 0,
            string fontName = "微软雅黑", double fontSize = 11.5,
            int titleColorWin32 = 2758415, int textColorWin32 = 2758415, int rowBgWin32 = 16777215)
        {
            var alarmStyles = new JArray();
            int[] trigTextColors =
            {
                ParseColorToWin32("#0F766E", 7239183), // Grade 0: 低
                ParseColorToWin32("#B45309", 611252),  // Grade 1: 正常
                ParseColorToWin32("#DC2626", 2500316), // Grade 2: 高
                ParseColorToWin32("#991B1B", 1776537), // Grade 3: 紧急
                textColorWin32, textColorWin32, textColorWin32, textColorWin32
            };
            for (int i = 0; i < 8; i++)
            {
                alarmStyles.Add(new JObject
                {
                    ["Flash"] = (i == 3),
                    ["Speed"] = -1,
                    ["TriggerStrBgColor"] = trigTextColors[i],
                    ["TriggerBgColor"] = rowBgWin32,
                    ["AlarmConfirmStrBgColor"] = textColorWin32,
                    ["AlarmConfirmBgColor"] = rowBgWin32,
                    ["AlarmRestoreStrBgColor"] = ParseColorToWin32("#059669", 6919685),
                    ["AlarmRestoreBgColor"] = rowBgWin32
                });
            }

            var prop = new JObject
            {
                ["$type"] = "Hmi.Units.Component.Alarm.AlarmDisPlay.AlarmDisPlayUint, Hmi.Units.Component",
                ["confirmMode"] = 0,
                ["GroupScopeFrom"] = Math.Max(0, Math.Min(254, groupFrom)),
                ["GroupScopeTo"] = Math.Max(0, Math.Min(254, groupTo)),
                ["IsUseTitle"] = !string.IsNullOrWhiteSpace(titleText),
                ["Res"] = MakeTxtDesc(titleText ?? (alarmMode == 1 ? "历史报警记录" : "实时报警监控")),
                ["TitleStringStyle"] = MakeTextStyle(fontName, Math.Max(10.0, fontSize + 0.5), titleColorWin32, 0),
                ["ListStringStyle"] = MakeTextStyle(fontName, fontSize, textColorWin32, 4),
                ["ListTitleStyle"] = MakeTextStyle(fontName, fontSize, titleColorWin32, 0),
                ["SameStyleUsed"] = false,
                ["FontSwitch"] = 0,
                ["AlarmStyles"] = alarmStyles,
                ["AlarmMode"] = alarmMode,
                ["AlarmCount"] = 100,
                ["AlarmPageCount"] = Math.Max(4, Math.Min(20, h / 34)),
                ["IsUseMultiLanguage"] = false,
                ["SearchGroup"] = 0,
                ["SearchNo"] = 0,
                ["SearchLevel"] = 0,
                ["SearchGroupVarId"] = MakeNullVarRef(),
                ["SearchNoVarId"] = MakeNullVarRef(),
                ["SearchLevelVarId"] = MakeNullVarRef(),
                ["DateFormat"] = 0,
                ["DateFormatStr"] = "{YYYY}/{MM}/{DD}",
                ["TimeFormat"] = 0,
                ["TimeFormatStr"] = "{HH:MM:SS}",
                ["OffX"] = MakeNullVarRef(),
                ["OffY"] = MakeNullVarRef()
            };
            PopulateBaseGeometry(prop, winNo, ctrlName, canvasX, canvasY, w, h, minSize: "120, 80");
            return WrapShape("Hmi.Units.Component.Alarm.AlarmDisPlay.AlarmDisPlayControl", prop, order, ctrlIdx, shapeType: 1);
        }

        /// <summary>
        /// Creates a 100% genuine native TouchWin Pro Alarm ConfigInfo entry for PagesGroup\Pages -> GlobalWindow.AlarmLogin.AlarmConfigProperty.ConfigInfoLst.
        /// registerType: 0 = Bit (M/X/Y/SM/S/T/C), 1 = Word (D/HD/SD/FD/PFW).
        /// triCondition: For Bit: 0=ON触发, 1=OFF触发; For Word: 0=等于, 1=不等于, 2=大于, 3=大于等于, 4=小于, 5=小于等于.
        /// </summary>
        public static JObject CreateAlarmConfigInfo(
            int groupNo, string groupSubName, int grade,
            int registerType, JObject readAddressRef,
            int triCondition, double conditionValue,
            string zhMessage,
            int tableNo = -1, int rowNo = -1,
            bool triggerBeeper = false, bool lightScreen = true,
            bool isPopwin = false, int popWinNo = -1)
        {
            int safeGroup = Math.Max(0, Math.Min(254, groupNo));
            int safeGrade = Math.Max(0, Math.Min(7, grade));
            string sub = string.IsNullOrWhiteSpace(groupSubName) ? $"Group{safeGroup}" : groupSubName.Trim();
            string grpDisp = $"第{safeGroup}组:{sub}";

            var res = MakeTxtDesc(zhMessage ?? "");
            if (tableNo >= 0 && rowNo >= 0)
            {
                res["TableNo"] = tableNo;
                res["RowNo"] = rowNo;
                res["TableName"] = $"[ID: {tableNo:000}]";
            }

            return new JObject
            {
                ["IsSelect"] = false,
                ["IsLightScreen"] = lightScreen,
                ["GroupName"] = safeGroup,
                ["AlarmGroupName"] = grpDisp,
                ["AlarmGroupNo"] = safeGroup,
                ["AlarmGroupSubName"] = string.IsNullOrWhiteSpace(groupSubName) ? "" : groupSubName.Trim(),
                ["Grade"] = safeGrade,
                ["RegisterType"] = registerType,
                ["ReadAddress"] = readAddressRef ?? MakeNullVarRef(),
                ["TriCondition"] = triCondition,
                ["ConditionValue"] = conditionValue,
                ["ConditionVarId"] = MakeNullVarRef(),
                ["DecimalNum"] = -1,
                ["Res"] = res,
                ["TrrigerBeeper"] = triggerBeeper ? 1 : 0,
                ["BeepTimeOut"] = 1,
                ["SoundRes"] = new JObject { ["KeyVal"] = null, ["Item"] = null, ["Addr"] = "0" },
                ["SoundPath"] = "",
                ["IsPopwin"] = isPopwin && popWinNo >= 0,
                ["PopWinNo"] = isPopwin && popWinNo >= 0 ? popWinNo : -1,
                ["PopMode"] = 0,
                ["PopTime"] = 1000,
                ["TimeFormat"] = 0,
                ["OffwinAlarmFinished"] = false,
                ["Contexts"] = new JArray(),
                ["AlarmVariableContent"] = new JArray(),
                ["IsEnableClickFrm"] = false,
                ["IsEnableAlarmFrm"] = false,
                ["AlarmEnsure"] = new JObject
                {
                    ["IsAlarmEnsureUsed"] = false,
                    ["EnsureVarIdRef"] = MakeNullVarRef(),
                    ["EnsureValue"] = 0.0
                }
            };
        }
    }
}
