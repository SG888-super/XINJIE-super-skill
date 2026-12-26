using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace XinjeTouchWinPro.McpServer
{
    public sealed class LayoutIssue
    {
        public string Severity { get; set; } // "error" | "warning" | "info"
        public string Kind { get; set; }     // "out_of_bounds" | "text_clip_width" | "text_clip_height" | "overlap" | "alignment_jitter"
        public string CtrlName { get; set; }
        public string ControlType { get; set; }
        public int ScreenX { get; set; }
        public int ScreenY { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public string Detail { get; set; }
    }

    public sealed class ScreenControlVisual
    {
        public int Index { get; set; }
        public string CtrlName { get; set; }
        public string ShortType { get; set; }
        public int Order { get; set; }
        public int CanvasX { get; set; }
        public int CanvasY { get; set; }
        public int ScreenX { get; set; }
        public int ScreenY { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public string Text { get; set; }
        public string FontName { get; set; }
        public float FontSize { get; set; }
        public int TextColorWin32 { get; set; }
        public int Align { get; set; }
        public int? FillColorWin32 { get; set; }
        public bool UseFill { get; set; }
        public int? BorderColorWin32 { get; set; }
        public int BorderWidth { get; set; }
        public bool UseBorder { get; set; }
        public int CornerRadius { get; set; }
        public bool IsHidden { get; set; }
        public string BindingLabel { get; set; }
        public bool IsCommonLayer { get; set; }
        public string ImageFileHash { get; set; }
        public string ImagePath { get; set; }
        public int? OnFillColorWin32 { get; set; }
    }

    /// <summary>
    /// Offline visual preview renderer & Windows GDI+ text-clipping / layout auditor for TouchWin Pro TS5 screens.
    /// Inspired by industrial HMI offline verification workflows: zero GUI needed, renders 1:1 PNGs and checks real font metrics.
    /// </summary>
    public static class TouchWinProRenderer
    {
        public static (int CtxX, int CtxY, int CtxW, int CtxH, Color BgColor) ParseCanvasMeta(JObject screenJson)
        {
            var cfg = screenJson["pageConfig"]?["cfg"] as JObject;
            int ctxW = cfg?["CtxWidth"]?.Value<int>() ?? 1024;
            int ctxH = cfg?["CtxHeight"]?.Value<int>() ?? 600;
            int ctxX = 300, ctxY = 300;
            string loc = cfg?["CtxLocation"]?.ToString();
            if (!string.IsNullOrWhiteSpace(loc))
            {
                var p = loc.Split(',');
                if (p.Length == 2)
                {
                    int.TryParse(p[0].Trim(), out ctxX);
                    int.TryParse(p[1].Trim(), out ctxY);
                }
            }
            Color bg = Color.FromArgb(240, 244, 248);
            string bgStr = cfg?["CtxBgColor"]?.ToString();
            if (!string.IsNullOrWhiteSpace(bgStr))
            {
                var p = bgStr.Split(',');
                if (p.Length == 3 &&
                    byte.TryParse(p[0].Trim(), out byte r) &&
                    byte.TryParse(p[1].Trim(), out byte g) &&
                    byte.TryParse(p[2].Trim(), out byte b))
                {
                    bg = Color.FromArgb(255, r, g, b);
                }
                else
                {
                    var named = Color.FromName(bgStr.Trim());
                    if (named.IsKnownColor) bg = named;
                }
            }
            else if (screenJson["WinColor"] != null)
            {
                bg = TouchWinProControlFactory.Win32ToColor(screenJson["WinColor"].Value<int>());
            }
            return (ctxX, ctxY, ctxW, ctxH, bg);
        }

        public static List<ScreenControlVisual> ExtractVisuals(
            JObject screenJson, int ctxX, int ctxY, Func<JObject, string> bindingFormatter,
            bool isCommonLayer = false,
            int previewLang = 0,
            Func<JObject, int, string> multiLangResolver = null,
            string workDir = null,
            string imageCacheDir = null)
        {
            var list = new List<ScreenControlVisual>();
            var shapes = screenJson["shapes"] as JArray;
            if (shapes == null) return list;

            for (int i = 0; i < shapes.Count; i++)
            {
                var sh = shapes[i] as JObject;
                if (sh == null) continue;
                var prop = sh["Property"] as JObject;
                if (prop == null) continue;

                string fullType = sh["$type"]?.ToString() ?? "Unknown";
                string shortType = fullType.Split(',')[0].Split('.').Last();

                int cx = prop["X"]?.Value<int>() ?? 0;
                int cy = prop["Y"]?.Value<int>() ?? 0;
                int w = prop["Width"]?.Value<int>() ?? 0;
                int h = prop["Height"]?.Value<int>() ?? 0;
                if (w <= 0) w = prop["OutRectW"]?.Value<int>() ?? 0;
                if (h <= 0) h = prop["OutRectH"]?.Value<int>() ?? 0;

                string txt = multiLangResolver != null ? multiLangResolver(prop, previewLang) : null;
                if (string.IsNullOrEmpty(txt)) txt = ExtractPrimaryText(prop);
                var (fn, fs, tc, align) = ExtractFontAndColor(prop, shortType, previewLang);
                var (useFill, fillClr, onFillClr, useBorder, borderClr, borderW, radius) = ExtractFillAndBorder(prop, shortType);
                string imgHash = ExtractImageFileHash(prop);
                string imgPath = (!string.IsNullOrEmpty(imgHash) && !string.IsNullOrEmpty(workDir) && !string.IsNullOrEmpty(imageCacheDir))
                    ? ResolveEmbeddedImagePath(workDir, imageCacheDir, imgHash)
                    : null;

                list.Add(new ScreenControlVisual
                {
                    Index = i,
                    CtrlName = prop["CtrlName"]?.ToString() ?? $"ctrl_{i}",
                    ShortType = shortType,
                    Order = sh["Order"]?.Value<int>() ?? i,
                    CanvasX = cx,
                    CanvasY = cy,
                    ScreenX = cx - ctxX,
                    ScreenY = cy - ctxY,
                    Width = w,
                    Height = h,
                    Text = txt,
                    FontName = fn,
                    FontSize = fs,
                    TextColorWin32 = tc,
                    Align = align,
                    UseFill = useFill,
                    FillColorWin32 = fillClr,
                    OnFillColorWin32 = onFillClr,
                    UseBorder = useBorder,
                    BorderColorWin32 = borderClr,
                    BorderWidth = borderW,
                    CornerRadius = radius,
                    IsHidden = sh["IsHide"]?.Value<bool>() ?? false,
                    BindingLabel = bindingFormatter != null ? bindingFormatter(prop) : "",
                    IsCommonLayer = isCommonLayer,
                    ImageFileHash = imgHash,
                    ImagePath = imgPath
                });
            }

            return list;
        }

        public static string ExtractImageFileHash(JObject prop)
        {
            if (prop == null) return null;
            string h = prop["ResIdRefs"]?[0]?["Item"]?["FileHash"]?.ToString();
            if (!string.IsNullOrWhiteSpace(h)) return h.Trim();
            h = prop["ImageRef"]?["Item"]?["FileHash"]?.ToString();
            if (!string.IsNullOrWhiteSpace(h)) return h.Trim();
            h = prop["PicRef"]?["Item"]?["FileHash"]?.ToString();
            if (!string.IsNullOrWhiteSpace(h)) return h.Trim();
            return null;
        }

        public static string ResolveEmbeddedImagePath(string workDir, string cacheDir, string fileHash)
        {
            if (string.IsNullOrWhiteSpace(workDir) || string.IsNullOrWhiteSpace(cacheDir) || string.IsNullOrWhiteSpace(fileHash))
                return null;
            try
            {
                Directory.CreateDirectory(cacheDir);
                foreach (var ext in new[] { ".png", ".gif", ".jpg", ".bmp" })
                {
                    string existing = Path.Combine(cacheDir, fileHash + ext);
                    if (File.Exists(existing)) return existing;
                }

                string xofPath = Path.Combine(workDir, "Resource", "OriginalFiles", fileHash + ".xof");
                if (!File.Exists(xofPath)) return null;

                var xof = JObject.Parse(File.ReadAllText(xofPath, System.Text.Encoding.UTF8));
                string b64 = xof["FileData"]?["$value"]?.ToString();
                if (string.IsNullOrEmpty(b64)) return null;

                byte[] bytes = Convert.FromBase64String(b64);
                if (bytes.Length < 4) return null;

                string extOut = ".png";
                if (bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46) extOut = ".gif";
                else if (bytes[0] == 0xFF && bytes[1] == 0xD8) extOut = ".jpg";
                else if (bytes[0] == 0x42 && bytes[1] == 0x4D) extOut = ".bmp";
                else if (bytes[0] == 0x89 && bytes[1] == 0x50) extOut = ".png";
                else return null; // skip SVG/non-raster formats

                string dest = Path.Combine(cacheDir, fileHash + extOut);
                File.WriteAllBytes(dest, bytes);
                return dest;
            }
            catch
            {
                return null;
            }
        }

        private static string ExtractPrimaryText(JObject prop)
        {
            var txt = prop["Txt"] as JObject;
            if (txt != null)
            {
                var manuals = txt["ManualTxts"] as JArray;
                if (manuals != null && manuals.Count > 0)
                {
                    string s0 = manuals[0]?.ToString();
                    if (!string.IsNullOrEmpty(s0)) return s0;
                }
                var defs = txt["DefaultText"] as JArray;
                if (defs != null && defs.Count > 0)
                {
                    string s0 = defs[0]?.ToString();
                    if (!string.IsNullOrEmpty(s0)) return s0;
                }
            }
            var res = prop["Res"] as JObject;
            if (res != null)
            {
                var manuals = res["ManualTxts"] as JArray;
                if (manuals != null && manuals.Count > 0)
                {
                    string s0 = manuals[0]?.ToString();
                    if (!string.IsNullOrEmpty(s0)) return s0;
                }
                var defs = res["DefaultText"] as JArray;
                if (defs != null && defs.Count > 0)
                {
                    string s0 = defs[0]?.ToString();
                    if (!string.IsNullOrEmpty(s0)) return s0;
                }
            }
            var desc = prop["CtrlTxtDesc"] as JObject;
            if (desc != null)
            {
                var manuals = desc["ManualTxts"] as JArray;
                if (manuals != null && manuals.Count > 0)
                {
                    string s0 = manuals[0]?.ToString();
                    if (!string.IsNullOrEmpty(s0)) return s0;
                }
            }
            return "";
        }

        private static (string FontName, float FontSize, int ColorWin32, int Align) ExtractFontAndColor(JObject prop, string shortType, int previewLang = 0)
        {
            JObject style = null;
            Func<JObject, JObject> pickLang = st =>
            {
                if (st == null) return null;
                var mutis = st["MutiStyles"] as JArray;
                if (mutis != null && previewLang >= 0 && previewLang < mutis.Count && mutis[previewLang] is JObject ml)
                    return ml;
                if (mutis != null && mutis.Count > 0 && mutis[0] is JObject m0)
                    return m0;
                return st;
            };

            if (prop["TextStyle"] is JObject ts) style = pickLang(ts);
            else if (prop["ClockFontStyle"] is JObject cfs) style = pickLang(cfs);
            else if (prop["DateFontStyle"] is JObject dfs) style = pickLang(dfs);
            else if (prop["TitleStringStyle"] is JObject ats) style = pickLang(ats);
            else if (prop["ListStringStyle"] is JObject als) style = pickLang(als);
            else if (prop["Css"] is JObject cssObj) style = pickLang(cssObj);
            else if (prop["Css"] is JArray cssArr && cssArr.Count > 0 && cssArr[0] is JObject c0) style = pickLang(c0);
            else if (prop["Csses"] is JArray csses && csses.Count > 0 && csses[0] is JObject cs0) style = pickLang(cs0);

            string fn = style?["Fonts"]?["Name"]?.ToString() ?? "微软雅黑";
            float fs = (float)(style?["Fonts"]?["Size"]?.Value<double>() ?? 12.0);
            if (fs <= 1f) fs = 12f;
            int clr = style?["Colors"]?.Value<int>() ?? 0;
            int align = style?["Align"]?.Value<int>() ?? 0;
            return (fn, fs, clr, align);
        }

        private static (bool UseFill, int? FillClr, int? OnFillClr, bool UseBorder, int? BorderClr, int BorderW, int Radius) ExtractFillAndBorder(JObject prop, string shortType)
        {
            if (shortType == "GRectangleControl")
            {
                var fill = prop["Fill"] as JObject;
                var line = prop["Line"] as JObject;
                bool uf = fill?["UseFillin"]?.Value<bool>() ?? true;
                int? fc = fill?["BackColor"]?.Value<int>();
                bool ub = prop["UseLine"]?.Value<bool>() ?? true;
                int? bc = line?["Color"]?.Value<int>();
                int bw = line?["Weight"]?.Value<int>() ?? 1;
                int rad = prop["CirDiameter"]?.Value<int>() ?? 0;
                return (uf, fc, null, ub, bc, bw, rad);
            }
            if (shortType == "StaticStringControl")
            {
                bool uf = prop["IsFillColor"]?.Value<bool>() ?? false;
                int? fc = prop["FillColor"]?.Value<int>();
                var border = prop["Border"] as JObject;
                bool ub = border?["IsBorder"]?.Value<bool>() ?? false;
                int? bc = border?["Colors"]?.Value<int>();
                int bw = border?["Size"]?.Value<int>() ?? 1;
                return (uf, fc, null, ub, bc, bw, 0);
            }
            // Extract native SvgProjectResourceItem FillLayer/GridLayer colors for buttons, lamps, digital boxes
            JObject svgKey = null;
            JObject svgOnKey = null;
            if (shortType == "DigitalControl") svgKey = prop["Key"] as JObject;
            else if (shortType == "KeypadControl" || shortType == "FunctionKeyControl")
            {
                var keys = prop["Keys"] as JArray;
                svgKey = keys?.FirstOrDefault() as JObject;
                if (keys != null && keys.Count > 1) svgOnKey = keys[1] as JObject;
            }
            else if (shortType == "PilotLampCommonControl")
            {
                var skeys = prop["StatusKeys"] as JArray;
                svgKey = skeys?.FirstOrDefault() as JObject;
                if (skeys != null && skeys.Count > 1) svgOnKey = skeys[1] as JObject;
            }

            int? onFc = null;
            var onFl = svgOnKey?["Item"]?["ImageConfig"]?["FillLayer"] as JObject;
            if ((onFl?["IsFillUsed"]?.Value<bool>() ?? false) && onFl?["BeginColor"] != null)
                onFc = TouchWinProControlFactory.ParseColorToWin32(onFl["BeginColor"].ToString(), 4891414);

            var ic = svgKey?["Item"]?["ImageConfig"] as JObject;
            if (ic != null)
            {
                var fl = ic["FillLayer"] as JObject;
                bool uf = fl?["IsFillUsed"]?.Value<bool>() ?? false;
                int? fc = null;
                if (uf && fl?["BeginColor"] != null)
                    fc = TouchWinProControlFactory.ParseColorToWin32(fl["BeginColor"].ToString(), 16777215);

                var gl = ic["GridLayer"] as JObject;
                bool ub = gl?["IsFillUsed"]?.Value<bool>() ?? false;
                int? bc = null;
                if (ub && gl?["BeginColor"] != null)
                    bc = TouchWinProControlFactory.ParseColorToWin32(gl["BeginColor"].ToString(), 13421772);
                return (uf, fc, onFc, ub, bc, 1, 6);
            }
            return (false, null, onFc, false, null, 1, 0);
        }

        public static List<LayoutIssue> AuditScreenLayout(
            JObject screenJson, Func<JObject, string> bindingFormatter = null,
            int previewLang = 0, Func<JObject, int, string> multiLangResolver = null)
        {
            var issues = new List<LayoutIssue>();
            var (ctxX, ctxY, ctxW, ctxH, _) = ParseCanvasMeta(screenJson);
            var visuals = ExtractVisuals(screenJson, ctxX, ctxY, bindingFormatter, false, previewLang, multiLangResolver);

            using (var bmp = new Bitmap(16, 16))
            using (var g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAlias;

                foreach (var v in visuals)
                {
                    if (v.IsHidden) continue;

                    // 1. Out of bounds check (allow 2px border tolerance)
                    if (v.ScreenX < -2 || v.ScreenY < -2 || v.ScreenX + v.Width > ctxW + 2 || v.ScreenY + v.Height > ctxH + 2)
                    {
                        issues.Add(new LayoutIssue
                        {
                            Severity = "error",
                            Kind = "out_of_bounds",
                            CtrlName = v.CtrlName,
                            ControlType = v.ShortType,
                            ScreenX = v.ScreenX,
                            ScreenY = v.ScreenY,
                            Width = v.Width,
                            Height = v.Height,
                            Detail = $"Control rect ({v.ScreenX},{v.ScreenY})-({v.ScreenX + v.Width},{v.ScreenY + v.Height}) exceeds screen canvas {ctxW}x{ctxH}."
                        });
                    }

                    // 2. Real Windows font metrics text-clipping check
                    string textToMeasure = v.Text;
                    if (string.IsNullOrEmpty(textToMeasure) && v.ShortType == "DigitalControl")
                        textToMeasure = "99999.9"; // conservative worst-case numeric width check

                    if (!string.IsNullOrWhiteSpace(textToMeasure) && v.Width > 0 && v.Height > 0)
                    {
                        using (var font = CreateSafeFont(v.FontName, v.FontSize))
                        {
                            var lines = textToMeasure.Replace("\r\n", "\n").Split('\n');
                            float maxLineW = 0f;
                            float totalH = 0f;
                            foreach (string ln in lines)
                            {
                                var sz = g.MeasureString(ln.Length == 0 ? " " : ln, font, 4096, StringFormat.GenericTypographic);
                                if (sz.Width > maxLineW) maxLineW = sz.Width;
                                totalH += sz.Height;
                            }

                            int padX = (v.ShortType == "StaticStringControl") ? 2 : 6;
                            int padY = 2;
                            if (maxLineW + padX > v.Width + 2)
                            {
                                issues.Add(new LayoutIssue
                                {
                                    Severity = "warning",
                                    Kind = "text_clip_width",
                                    CtrlName = v.CtrlName,
                                    ControlType = v.ShortType,
                                    ScreenX = v.ScreenX,
                                    ScreenY = v.ScreenY,
                                    Width = v.Width,
                                    Height = v.Height,
                                    Detail = $"Text '{Truncate(textToMeasure, 24)}' measured width {maxLineW:F1}px (+{padX}px pad) exceeds box width {v.Width}px (font {v.FontName} {v.FontSize:F1}pt)."
                                });
                            }
                            if (totalH + padY > v.Height + 3)
                            {
                                issues.Add(new LayoutIssue
                                {
                                    Severity = "warning",
                                    Kind = "text_clip_height",
                                    CtrlName = v.CtrlName,
                                    ControlType = v.ShortType,
                                    ScreenX = v.ScreenX,
                                    ScreenY = v.ScreenY,
                                    Width = v.Width,
                                    Height = v.Height,
                                    Detail = $"Text '{Truncate(textToMeasure, 24)}' measured height {totalH:F1}px exceeds box height {v.Height}px (font {v.FontName} {v.FontSize:F1}pt)."
                                });
                            }
                        }
                    }
                }

                // 3. Interactive control overlap check (exclude background rectangles & GIFs)
                var interactive = visuals.Where(v =>
                    !v.IsHidden &&
                    v.ShortType != "GRectangleControl" &&
                    v.ShortType != "GGifPicControl" &&
                    v.Width > 0 && v.Height > 0).ToList();

                for (int i = 0; i < interactive.Count; i++)
                {
                    var a = interactive[i];
                    var ra = new Rectangle(a.ScreenX, a.ScreenY, a.Width, a.Height);
                    for (int j = i + 1; j < interactive.Count; j++)
                    {
                        var b = interactive[j];
                        var rb = new Rectangle(b.ScreenX, b.ScreenY, b.Width, b.Height);
                        var inter = Rectangle.Intersect(ra, rb);
                        if (inter.Width >= 6 && inter.Height >= 6)
                        {
                            // Ignore if one is a StaticString label sitting strictly inside a large container
                            int areaMin = Math.Min(a.Width * a.Height, b.Width * b.Height);
                            int areaInter = inter.Width * inter.Height;
                            if (areaMin > 0 && (double)areaInter / areaMin >= 0.20)
                            {
                                issues.Add(new LayoutIssue
                                {
                                    Severity = "warning",
                                    Kind = "overlap",
                                    CtrlName = $"{a.CtrlName} <-> {b.CtrlName}",
                                    ControlType = $"{a.ShortType}/{b.ShortType}",
                                    ScreenX = inter.X,
                                    ScreenY = inter.Y,
                                    Width = inter.Width,
                                    Height = inter.Height,
                                    Detail = $"Controls '{a.CtrlName}' and '{b.CtrlName}' overlap by {inter.Width}x{inter.Height}px at ({inter.X},{inter.Y})."
                                });
                            }
                        }
                    }
                }
            }

            return issues;
        }

        public static Dictionary<string, object> RenderScreenPng(
            JObject screenJson,
            List<JObject> bottomLayerScreens,
            string outputPngPath,
            Func<JObject, string> bindingFormatter,
            bool showDiagnosticOverlay,
            int previewLang = 0,
            Func<JObject, int, string> multiLangResolver = null,
            List<JObject> topLayerScreens = null,
            string workDir = null,
            string imageCacheDir = null)
        {
            var (ctxX, ctxY, ctxW, ctxH, bgColor) = ParseCanvasMeta(screenJson);
            var issues = AuditScreenLayout(screenJson, bindingFormatter, previewLang, multiLangResolver);

            var allVisuals = new List<ScreenControlVisual>();
            if (bottomLayerScreens != null)
            {
                foreach (var cj in bottomLayerScreens)
                {
                    var (ccx, ccy, _, _, _) = ParseCanvasMeta(cj);
                    allVisuals.AddRange(ExtractVisuals(cj, ccx, ccy, bindingFormatter, isCommonLayer: true, previewLang: previewLang, multiLangResolver: multiLangResolver, workDir: workDir, imageCacheDir: imageCacheDir));
                }
            }
            allVisuals.AddRange(ExtractVisuals(screenJson, ctxX, ctxY, bindingFormatter, isCommonLayer: false, previewLang: previewLang, multiLangResolver: multiLangResolver, workDir: workDir, imageCacheDir: imageCacheDir));
            if (topLayerScreens != null)
            {
                foreach (var tj in topLayerScreens)
                {
                    var (tcx, tcy, _, _, _) = ParseCanvasMeta(tj);
                    allVisuals.AddRange(ExtractVisuals(tj, tcx, tcy, bindingFormatter, isCommonLayer: true, previewLang: previewLang, multiLangResolver: multiLangResolver, workDir: workDir, imageCacheDir: imageCacheDir));
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPngPath)));

            using (var bmp = new Bitmap(Math.Max(1, ctxW), Math.Max(1, ctxH)))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.Clear(bgColor);

                // Draw common layer first, then main screen controls in native order
                bool isDarkCanvas = (0.299 * bgColor.R + 0.587 * bgColor.G + 0.114 * bgColor.B) < 95.0;
                foreach (var v in allVisuals)
                {
                    if (v.IsHidden || v.Width <= 0 || v.Height <= 0) continue;
                    DrawControl(g, v, isDarkCanvas, previewLang);
                }

                if (showDiagnosticOverlay)
                {
                    foreach (var iss in issues)
                    {
                        Color overlayClr = iss.Severity == "error" ? Color.FromArgb(220, 239, 68, 68) : Color.FromArgb(210, 245, 158, 11);
                        using (var pen = new Pen(overlayClr, 2f) { DashStyle = DashStyle.Dash })
                        {
                            int rx = Math.Max(0, Math.Min(ctxW - 2, iss.ScreenX));
                            int ry = Math.Max(0, Math.Min(ctxH - 2, iss.ScreenY));
                            int rw = Math.Max(4, Math.Min(ctxW - rx - 1, iss.Width));
                            int rh = Math.Max(4, Math.Min(ctxH - ry - 1, iss.Height));
                            g.DrawRectangle(pen, rx, ry, rw, rh);
                        }
                    }
                }

                bmp.Save(outputPngPath, ImageFormat.Png);
            }

            return new Dictionary<string, object>
            {
                ["outputPngPath"] = Path.GetFullPath(outputPngPath),
                ["width"] = ctxW,
                ["height"] = ctxH,
                ["renderedControlCount"] = allVisuals.Count,
                ["issueCount"] = issues.Count,
                ["errorCount"] = issues.Count(i => i.Severity == "error"),
                ["warningCount"] = issues.Count(i => i.Severity == "warning")
            };
        }

        private static void DrawControl(Graphics g, ScreenControlVisual v, bool isDarkCanvas, int previewLang)
        {
            var rect = new Rectangle(v.ScreenX, v.ScreenY, v.Width, v.Height);
            int rad = Math.Min(v.CornerRadius, Math.Min(v.Width, v.Height) / 2);

            switch (v.ShortType)
            {
                case "GRectangleControl":
                    if (v.UseFill && v.FillColorWin32.HasValue)
                    {
                        using (var br = new SolidBrush(TouchWinProControlFactory.Win32ToColor(v.FillColorWin32.Value)))
                            FillRoundedRect(g, br, rect, rad);
                    }
                    if (v.UseBorder && v.BorderColorWin32.HasValue && v.BorderWidth > 0)
                    {
                        using (var pen = new Pen(TouchWinProControlFactory.Win32ToColor(v.BorderColorWin32.Value), v.BorderWidth))
                            DrawRoundedRect(g, pen, rect, rad);
                    }
                    break;

                case "StaticStringControl":
                    if (v.UseFill && v.FillColorWin32.HasValue)
                    {
                        using (var br = new SolidBrush(TouchWinProControlFactory.Win32ToColor(v.FillColorWin32.Value)))
                            g.FillRectangle(br, rect);
                    }
                    if (v.UseBorder && v.BorderColorWin32.HasValue && v.BorderWidth > 0)
                    {
                        using (var pen = new Pen(TouchWinProControlFactory.Win32ToColor(v.BorderColorWin32.Value), v.BorderWidth))
                            g.DrawRectangle(pen, rect);
                    }
                    DrawAlignedText(g, v.Text, v.FontName, v.FontSize, TouchWinProControlFactory.Win32ToColor(v.TextColorWin32), rect, v.Align);
                    break;

                case "DigitalControl":
                    {
                        Color bg = (v.UseFill && v.FillColorWin32.HasValue) ? TouchWinProControlFactory.Win32ToColor(v.FillColorWin32.Value) : Color.FromArgb(245, 250, 255);
                        Color bd = (v.UseBorder && v.BorderColorWin32.HasValue) ? TouchWinProControlFactory.Win32ToColor(v.BorderColorWin32.Value) : Color.FromArgb(148, 163, 184);
                        using (var br = new SolidBrush(bg))
                        using (var pen = new Pen(bd, 1.5f))
                        {
                            FillRoundedRect(g, br, rect, 4);
                            DrawRoundedRect(g, pen, rect, 4);
                        }
                        string disp = string.IsNullOrEmpty(v.BindingLabel) ? "0.00" : v.BindingLabel;
                        DrawCenteredText(g, disp, v.FontName, Math.Min(v.FontSize, 12f), TouchWinProControlFactory.Win32ToColor(v.TextColorWin32), rect);
                    }
                    break;

                case "FunctionKeyControl":
                    {
                        Color bg = (v.UseFill && v.FillColorWin32.HasValue) ? TouchWinProControlFactory.Win32ToColor(v.FillColorWin32.Value) : Color.FromArgb(30, 64, 175);
                        Color fg = TouchWinProControlFactory.Win32ToColor(v.TextColorWin32);
                        // Active-language visual feedback for PFW260 ZH/EN switcher pills
                        string cleanTxt = (v.Text ?? "").Replace("●", "").Trim();
                        bool isZhPill = v.CtrlName == "FB_W1_ZH" || (cleanTxt == "中文" && v.ScreenY < 90);
                        bool isEnPill = v.CtrlName == "FB_W1_EN" || (cleanTxt.Equals("EN", StringComparison.OrdinalIgnoreCase) && v.ScreenY < 90);
                        if (isZhPill || isEnPill)
                        {
                            bool isActiveLang = (isZhPill && previewLang == 0) || (isEnPill && previewLang == 1);
                            if (isActiveLang && v.OnFillColorWin32.HasValue)
                            {
                                bg = TouchWinProControlFactory.Win32ToColor(v.OnFillColorWin32.Value);
                                fg = Color.White;
                            }
                            else if (!isActiveLang)
                            {
                                bool lightPill = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) > 160;
                                fg = lightPill ? Color.FromArgb(100, 116, 139) : Color.FromArgb(148, 163, 184);
                            }
                        }
                        using (var br = new SolidBrush(bg))
                        using (var pen = new Pen(Darken(bg, 0.82f), 1.5f))
                        {
                            FillRoundedRect(g, br, rect, 6);
                            DrawRoundedRect(g, pen, rect, 6);
                        }
                        DrawCenteredText(g, string.IsNullOrEmpty(v.Text) ? v.CtrlName : v.Text, v.FontName, v.FontSize, fg, rect);
                    }
                    break;

                case "KeypadControl":
                    {
                        Color bg = (v.UseFill && v.FillColorWin32.HasValue) ? TouchWinProControlFactory.Win32ToColor(v.FillColorWin32.Value) : Color.FromArgb(226, 232, 240);
                        using (var br = new SolidBrush(bg))
                        using (var pen = new Pen(Darken(bg, 0.82f), 1.5f))
                        {
                            FillRoundedRect(g, br, rect, 6);
                            DrawRoundedRect(g, pen, rect, 6);
                        }
                        DrawCenteredText(g, string.IsNullOrEmpty(v.Text) ? v.CtrlName : v.Text, v.FontName, v.FontSize, TouchWinProControlFactory.Win32ToColor(v.TextColorWin32), rect);
                    }
                    break;

                case "PilotLampCommonControl":
                    {
                        Color bg = (v.UseFill && v.FillColorWin32.HasValue) ? TouchWinProControlFactory.Win32ToColor(v.FillColorWin32.Value) : Color.FromArgb(203, 213, 225);
                        Color dotClr = v.OnFillColorWin32.HasValue ? TouchWinProControlFactory.Win32ToColor(v.OnFillColorWin32.Value) : Color.FromArgb(34, 197, 94);
                        bool isCircle = Math.Abs(v.Width - v.Height) <= 6 && v.Width <= 56;
                        using (var br = new SolidBrush(bg))
                        using (var pen = new Pen(Darken(bg, 0.78f), 1.5f))
                        {
                            if (isCircle)
                            {
                                g.FillEllipse(br, rect);
                                g.DrawEllipse(pen, rect);
                            }
                            else
                            {
                                FillRoundedRect(g, br, rect, 8);
                                DrawRoundedRect(g, pen, rect, 8);
                                int dotSize = rect.Height <= 36 ? 9 : 8;
                                int dotY = rect.Height <= 36 ? rect.Y + (rect.Height - dotSize) / 2 : rect.Y + 6;
                                using (var dotBr = new SolidBrush(dotClr))
                                    g.FillEllipse(dotBr, rect.X + 8, dotY, dotSize, dotSize);
                            }
                        }
                        Rectangle txtRect = (!isCircle && rect.Height <= 36)
                            ? new Rectangle(rect.X + 14, rect.Y, Math.Max(10, rect.Width - 16), rect.Height)
                            : rect;
                        DrawCenteredText(g, string.IsNullOrEmpty(v.Text) ? v.BindingLabel : v.Text, v.FontName, v.FontSize, TouchWinProControlFactory.Win32ToColor(v.TextColorWin32), txtRect);
                    }
                    break;

                case "GGifPicControl":
                case "GPicControl":
                case "PictureControl":
                    if (!string.IsNullOrEmpty(v.ImagePath) && File.Exists(v.ImagePath))
                    {
                        try
                        {
                            using (var img = Image.FromFile(v.ImagePath))
                                g.DrawImage(img, rect);
                            break;
                        }
                        catch { }
                    }
                    using (var br = new SolidBrush(Color.FromArgb(40, 148, 163, 184)))
                    using (var pen = new Pen(Color.FromArgb(100, 116, 139), 1f) { DashStyle = DashStyle.Dot })
                    {
                        g.FillRectangle(br, rect);
                        g.DrawRectangle(pen, rect);
                    }
                    DrawCenteredText(g, $"[{v.ShortType}]", "微软雅黑", 9f, Color.FromArgb(51, 65, 85), rect);
                    break;

                case "AlarmDisPlayControl":
                    using (var br = new SolidBrush(isDarkCanvas ? Color.FromArgb(30, 19, 34) : Color.FromArgb(254, 242, 242)))
                    using (var pen = new Pen(isDarkCanvas ? Color.FromArgb(244, 63, 94) : Color.FromArgb(220, 38, 38), 1.5f))
                    {
                        g.FillRectangle(br, rect);
                        g.DrawRectangle(pen, rect);
                    }
                    DrawCenteredText(g, previewLang == 1 ? "[Active Alarm Table]" : "[报警信息显示栏]", "微软雅黑", 11f, isDarkCanvas ? Color.FromArgb(251, 113, 133) : Color.FromArgb(185, 28, 28), rect);
                    break;

                case "ClockBubbleControl":
                case "DateBubbleControl":
                    using (var br = new SolidBrush(isDarkCanvas ? Color.FromArgb(19, 29, 49) : Color.FromArgb(241, 245, 249)))
                    using (var pen = new Pen(isDarkCanvas ? Color.FromArgb(38, 59, 89) : Color.FromArgb(148, 163, 184), 1f))
                    {
                        g.FillRectangle(br, rect);
                        g.DrawRectangle(pen, rect);
                    }
                    DrawCenteredText(g, v.ShortType == "ClockBubbleControl" ? "12:00:00" : "2026-12-26", v.FontName, v.FontSize, isDarkCanvas ? Color.FromArgb(226, 232, 240) : Color.FromArgb(30, 41, 59), rect);
                    break;

                default:
                    using (var br = new SolidBrush(Color.FromArgb(60, 148, 163, 184)))
                    using (var pen = new Pen(Color.FromArgb(100, 116, 139), 1f) { DashStyle = DashStyle.Dot })
                    {
                        g.FillRectangle(br, rect);
                        g.DrawRectangle(pen, rect);
                    }
                    DrawCenteredText(g, $"[{v.ShortType}]", "微软雅黑", 9f, Color.FromArgb(51, 65, 85), rect);
                    break;
            }
        }

        private static void DrawCenteredText(Graphics g, string text, string fontName, float fontSize, Color color, Rectangle rect)
        {
            DrawAlignedText(g, text, fontName, fontSize, color, rect, 0);
        }

        private static void DrawAlignedText(Graphics g, string text, string fontName, float fontSize, Color color, Rectangle rect, int align)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (var font = CreateSafeFont(fontName, fontSize))
            using (var br = new SolidBrush(color))
            using (var sf = new StringFormat())
            {
                // Hmi.Project.Enums.Alignments: 0=MC, 1=TC, 2=BC, 4=ML, 5=TL, 6=BL, 8=MR, 9=TR, 10=BR
                int hBits = align & 0x0C;
                int vBits = align & 0x03;
                sf.Alignment = hBits == 4 ? StringAlignment.Near : (hBits == 8 ? StringAlignment.Far : StringAlignment.Center);
                sf.LineAlignment = vBits == 1 ? StringAlignment.Near : (vBits == 2 ? StringAlignment.Far : StringAlignment.Center);
                var drawRect = hBits == 4 ? new Rectangle(rect.X + 4, rect.Y, Math.Max(4, rect.Width - 4), rect.Height)
                             : (hBits == 8 ? new Rectangle(rect.X, rect.Y, Math.Max(4, rect.Width - 4), rect.Height) : rect);
                g.DrawString(text, font, br, drawRect, sf);
            }
        }

        private static Font CreateSafeFont(string fontName, float sizePt)
        {
            float sz = Math.Max(6f, Math.Min(72f, sizePt));
            try { return new Font(string.IsNullOrWhiteSpace(fontName) ? "微软雅黑" : fontName, sz, FontStyle.Regular, GraphicsUnit.Point); }
            catch { return new Font(FontFamily.GenericSansSerif, sz, FontStyle.Regular, GraphicsUnit.Point); }
        }

        private static void FillRoundedRect(Graphics g, Brush brush, Rectangle r, int radius)
        {
            if (radius <= 1) { g.FillRectangle(brush, r); return; }
            using (var path = CreateRoundedPath(r, radius)) g.FillPath(brush, path);
        }

        private static void DrawRoundedRect(Graphics g, Pen pen, Rectangle r, int radius)
        {
            if (radius <= 1) { g.DrawRectangle(pen, r); return; }
            using (var path = CreateRoundedPath(r, radius)) g.DrawPath(pen, path);
        }

        private static GraphicsPath CreateRoundedPath(Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Color Darken(Color c, float factor)
        {
            return Color.FromArgb(c.A, (int)(c.R * factor), (int)(c.G * factor), (int)(c.B * factor));
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", "").Replace("\n", "\\n");
            return s.Length <= max ? s : s.Substring(0, max) + "...";
        }
    }
}
