using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace XinjeHmiStudio
{
    public sealed class StudioControlModel
    {
        public int Index;
        public string CtrlName;
        public string Type;
        public string Layer; // "bottom" | "main" | "top"
        public int SourceWinId;
        public int Order;
        public int Sx, Sy, W, H;
        public string TextZh;
        public string TextEn;
        public string OnTextZh;
        public string OnTextEn;
        public string FontName;
        public double FontSize;
        public string FontNameEn;
        public double FontSizeEn;
        public int Align;
        public string TextColor;
        public string FillColor;
        public string OnFillColor;
        public bool UseFill;
        public string BorderColor;
        public int BorderWidth;
        public bool UseBorder;
        public int CornerRadius;
        public bool IsHidden;
        public string ImagePath;
        public string BindingLabel;
        public string Bindings;
        public int JumpWinNo = -1;

        public bool IsMainLayer => string.Equals(Layer, "main", StringComparison.OrdinalIgnoreCase);

        public string GetDisplayText(int lang)
        {
            if (lang == 1 && !string.IsNullOrEmpty(TextEn)) return TextEn;
            return TextZh ?? "";
        }

        public float GetDisplayFontSize(int lang)
        {
            double sz = (lang == 1 && FontSizeEn > 1.0) ? FontSizeEn : FontSize;
            return (float)Math.Max(6.0, Math.Min(72.0, sz > 1.0 ? sz : 12.0));
        }

        public string GetDisplayFontName(int lang)
        {
            if (lang == 1 && !string.IsNullOrWhiteSpace(FontNameEn)) return FontNameEn;
            return string.IsNullOrWhiteSpace(FontName) ? "微软雅黑" : FontName;
        }

        public StudioControlModel Clone()
        {
            return (StudioControlModel)MemberwiseClone();
        }

        public override string ToString()
        {
            string layerTag = Layer == "bottom" ? $"[底层W{SourceWinId}] " : (Layer == "top" ? $"[顶层W{SourceWinId}] " : "");
            string shortT = (Type ?? "").Replace("Control", "").Replace("Common", "");
            string preview = string.IsNullOrEmpty(TextZh) ? (string.IsNullOrEmpty(BindingLabel) ? "" : " {" + BindingLabel + "}") : "「" + TextZh.Replace("\r", "").Replace("\n", " ") + "」";
            return $"{layerTag}{CtrlName} ({shortT}){preview}";
        }
    }

    public sealed class StudioLayoutIssue
    {
        public string Severity;
        public string Kind;
        public string CtrlName;
        public int Sx, Sy, W, H;
        public string Detail;
    }

    /// <summary>
    /// 60fps double-buffered interactive vector HMI canvas.
    /// Renders bottom/main/top layers + actual embedded PNG/GIF images with instant drag-move, 8-handle resize, and arrow-key nudge.
    /// </summary>
    public sealed class HmiCanvasControl : Control
    {
        private enum DragMode
        {
            None, Move, Marquee,
            ResizeTL, ResizeT, ResizeTR, ResizeR, ResizeBR, ResizeB, ResizeBL, ResizeL
        }

        private readonly Dictionary<string, Image> _imageCache = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);

        public int CanvasWidth { get; set; } = 1024;
        public int CanvasHeight { get; set; } = 600;
        public Color CanvasBgColor { get; set; } = Color.FromArgb(241, 245, 249);
        public int PreviewLang { get; set; } = 0; // 0=ZH, 1=EN
        public bool ShowCommonLayer { get; set; } = true;
        public bool ShowDiagnosticOverlay { get; set; } = false;
        public bool ShowGrid { get; set; } = false;
        public int SnapGrid { get; set; } = 1; // 1px exact by default
        public float ZoomFactor { get; set; } = 0f; // 0 = auto fit
        public bool HasLoadedProject { get; set; } = false;

        public List<StudioControlModel> ControlsList { get; private set; } = new List<StudioControlModel>();
        public List<StudioLayoutIssue> LayoutIssues { get; private set; } = new List<StudioLayoutIssue>();
        public StudioControlModel SelectedControl { get; set; }
        public List<StudioControlModel> SelectedControls { get; } = new List<StudioControlModel>();
        public StudioControlModel HoveredControl { get; private set; }

        public event Action<StudioControlModel> ControlSelected;
        public event Action<List<StudioControlModel>> SelectionChanged;
        public event Action<StudioControlModel> ControlGeometryChanging;
        public event Action<StudioControlModel, int, int, int, int> ControlGeometryCommitted; // ctrl, oldSx, oldSy, oldW, oldH
        public event Action<List<Tuple<StudioControlModel, int, int, int, int>>> MultiGeometryCommitted;
        public event Action<int, string> LayerControlDoubleClicked; // sourceWinId, ctrlName

        private DragMode _dragMode = DragMode.None;
        private Point _dragStartCanvas;
        private Point _marqueeStartClient;
        private Point _marqueeCurrClient;
        private int _origSx, _origSy, _origW, _origH;
        private readonly List<Tuple<StudioControlModel, int, int, int, int>> _groupOrigGeom = new List<Tuple<StudioControlModel, int, int, int, int>>();
        private bool _dragMoved;

        // Cached viewport transform
        private RectangleF _viewportRect;
        private float _scale = 1f;

        private const int HandleHalf = 4;

        public HmiCanvasControl()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.Selectable, true);
            BackColor = Color.FromArgb(203, 213, 225);
            TabStop = true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ClearImageCache();
            base.Dispose(disposing);
        }

        public void ClearImageCache()
        {
            foreach (var img in _imageCache.Values)
            {
                try { img?.Dispose(); } catch { }
            }
            _imageCache.Clear();
        }

        public void SetScreenData(
            int width, int height, Color bgColor,
            List<StudioControlModel> controls,
            List<StudioLayoutIssue> issues)
        {
            CanvasWidth = Math.Max(64, width);
            CanvasHeight = Math.Max(64, height);
            CanvasBgColor = bgColor;
            ControlsList = controls ?? new List<StudioControlModel>();
            LayoutIssues = issues ?? new List<StudioLayoutIssue>();
            SelectedControl = null;
            SelectedControls.Clear();
            HoveredControl = null;
            _dragMode = DragMode.None;
            Invalidate();
        }

        public void SetSingleSelection(StudioControlModel ctrl)
        {
            SelectedControls.Clear();
            SelectedControl = ctrl;
            if (ctrl != null) SelectedControls.Add(ctrl);
            Invalidate();
        }

        public void SetMultiSelection(IEnumerable<StudioControlModel> ctrls, bool fireEvent = true)
        {
            SelectedControls.Clear();
            if (ctrls != null)
            {
                foreach (var c in ctrls)
                {
                    if (c != null && !SelectedControls.Contains(c))
                        SelectedControls.Add(c);
                }
            }
            SelectedControl = SelectedControls.Count > 0 ? SelectedControls[0] : null;
            Invalidate();
            if (fireEvent)
            {
                ControlSelected?.Invoke(SelectedControl);
                SelectionChanged?.Invoke(new List<StudioControlModel>(SelectedControls));
            }
        }

        private void ComputeViewport()
        {
            int pad = 16;
            float availW = Math.Max(32, Width - pad * 2);
            float availH = Math.Max(32, Height - pad * 2);
            if (ZoomFactor > 0.05f)
            {
                _scale = ZoomFactor;
            }
            else
            {
                float sx = availW / CanvasWidth;
                float sy = availH / CanvasHeight;
                _scale = Math.Min(sx, sy);
            }
            float drawW = CanvasWidth * _scale;
            float drawH = CanvasHeight * _scale;
            float ox = (Width - drawW) / 2f;
            float oy = (Height - drawH) / 2f;
            _viewportRect = new RectangleF(ox, oy, drawW, drawH);
        }

        private Point ClientToCanvas(Point pt)
        {
            ComputeViewport();
            int cx = (int)Math.Round((pt.X - _viewportRect.X) / _scale);
            int cy = (int)Math.Round((pt.Y - _viewportRect.Y) / _scale);
            return new Point(cx, cy);
        }

        private PointF CanvasToClient(float cx, float cy)
        {
            return new PointF(_viewportRect.X + cx * _scale, _viewportRect.Y + cy * _scale);
        }

        private RectangleF CanvasRectToClient(Rectangle r)
        {
            return new RectangleF(
                _viewportRect.X + r.X * _scale,
                _viewportRect.Y + r.Y * _scale,
                r.Width * _scale,
                r.Height * _scale);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            ComputeViewport();

            // Subtle drop shadow under HMI screen
            using (var sh = new SolidBrush(Color.FromArgb(45, 15, 23, 42)))
                g.FillRectangle(sh, _viewportRect.X + 4, _viewportRect.Y + 4, _viewportRect.Width, _viewportRect.Height);

            // Clip & transform into exact 1:1 HMI canvas coordinates
            var saved = g.Save();
            g.SetClip(_viewportRect);
            g.TranslateTransform(_viewportRect.X, _viewportRect.Y);
            g.ScaleTransform(_scale, _scale);

            using (var bgBr = new SolidBrush(CanvasBgColor))
                g.FillRectangle(bgBr, 0, 0, CanvasWidth, CanvasHeight);

            if (!HasLoadedProject)
            {
                using (var cardBr = new SolidBrush(Color.FromArgb(248, 250, 252)))
                using (var cardPen = new Pen(Color.FromArgb(203, 213, 225), 1.5f) { DashStyle = DashStyle.Dash })
                {
                    var cardR = new Rectangle(CanvasWidth / 2 - 320, CanvasHeight / 2 - 120, 640, 240);
                    FillRoundedRect(g, cardBr, cardR, 14);
                    DrawRoundedRect(g, cardPen, cardR, 14);
                    DrawAlignedText(g, "XINJIE HMI Studio — 信捷 TS 通用实时矢量工作台", "微软雅黑", 16f, Color.FromArgb(15, 23, 42), new Rectangle(cardR.X, cardR.Y + 34, cardR.Width, 34), 0);
                    DrawAlignedText(g, "拖入任意信捷 .xjp 工程，或点击顶部「打开 .xjp」/「新建 TS5」开始制作", "微软雅黑", 11.5f, Color.FromArgb(71, 85, 105), new Rectangle(cardR.X, cardR.Y + 84, cardR.Width, 30), 0);
                    DrawAlignedText(g, "支持：多版本同页对比 · 拖框多选批量改字体/字号/配色 · 一键对齐/自适应 · 报警CSV双语导入", "微软雅黑", 10f, Color.FromArgb(15, 118, 110), new Rectangle(cardR.X + 16, cardR.Y + 130, cardR.Width - 32, 30), 0);
                    DrawAlignedText(g, "安全承诺：100% 原生真控件 · 绝不修改原文件 · 每次保存经官方 TouchWin Pro DLL 强校验", "微软雅黑", 9.5f, Color.FromArgb(100, 116, 139), new Rectangle(cardR.X + 16, cardR.Y + 174, cardR.Width - 32, 28), 0);
                }
            }

            if (ShowGrid)
            {
                using (var gp = new Pen(Color.FromArgb(24, 15, 23, 42), 1f))
                {
                    for (int gx = 0; gx < CanvasWidth; gx += 20) g.DrawLine(gp, gx, 0, gx, CanvasHeight);
                    for (int gy = 0; gy < CanvasHeight; gy += 20) g.DrawLine(gp, 0, gy, CanvasWidth, gy);
                }
            }

            // 1. Draw controls in native layer order: bottom -> main -> top
            foreach (var c in ControlsList)
            {
                if (c.IsHidden || c.W <= 0 || c.H <= 0) continue;
                if (!c.IsMainLayer && !ShowCommonLayer) continue;
                DrawControl(g, c);
            }

            // 2. Diagnostic overlay
            if (ShowDiagnosticOverlay && LayoutIssues != null)
            {
                foreach (var iss in LayoutIssues)
                {
                    Color oc = iss.Severity == "error" ? Color.FromArgb(225, 239, 68, 68) : Color.FromArgb(215, 245, 158, 11);
                    using (var pen = new Pen(oc, 2f) { DashStyle = DashStyle.Dash })
                    {
                        int rx = Math.Max(0, Math.Min(CanvasWidth - 2, iss.Sx));
                        int ry = Math.Max(0, Math.Min(CanvasHeight - 2, iss.Sy));
                        int rw = Math.Max(4, Math.Min(CanvasWidth - rx - 1, iss.W));
                        int rh = Math.Max(4, Math.Min(CanvasHeight - ry - 1, iss.H));
                        g.DrawRectangle(pen, rx, ry, rw, rh);
                    }
                }
            }

            g.Restore(saved);

            // Crisp frame border around HMI viewport
            using (var framePen = new Pen(Color.FromArgb(148, 163, 184), 1f))
                g.DrawRectangle(framePen, _viewportRect.X, _viewportRect.Y, _viewportRect.Width, _viewportRect.Height);

            // 3. Hover highlight (in crisp screen pixels so lines stay 1px sharp)
            if (HoveredControl != null && HoveredControl != SelectedControl && _dragMode == DragMode.None)
            {
                var hr = CanvasRectToClient(new Rectangle(HoveredControl.Sx, HoveredControl.Sy, Math.Max(4, HoveredControl.W), Math.Max(4, HoveredControl.H)));
                Color hc = HoveredControl.IsMainLayer ? Color.FromArgb(180, 15, 118, 110) : Color.FromArgb(180, 217, 119, 6);
                using (var pen = new Pen(hc, 1.5f) { DashStyle = DashStyle.Dash })
                    g.DrawRectangle(pen, hr.X, hr.Y, hr.Width, hr.Height);
            }

            // 4. Selection box(es) + 8 resize handles + floating coordinate HUD
            if (SelectedControls.Count > 1)
            {
                float minX = float.MaxValue, minY = float.MaxValue, maxR = float.MinValue, maxB = float.MinValue;
                for (int i = 0; i < SelectedControls.Count; i++)
                {
                    var sc = SelectedControls[i];
                    if (!sc.IsMainLayer && !ShowCommonLayer) continue;
                    var sr = CanvasRectToClient(new Rectangle(sc.Sx, sc.Sy, Math.Max(4, sc.W), Math.Max(4, sc.H)));
                    if (sr.Left < minX) minX = sr.Left;
                    if (sr.Top < minY) minY = sr.Top;
                    if (sr.Right > maxR) maxR = sr.Right;
                    if (sr.Bottom > maxB) maxB = sr.Bottom;
                    Color clr = i == 0 ? Color.FromArgb(37, 99, 235) : Color.FromArgb(14, 165, 233);
                    using (var fill = new SolidBrush(Color.FromArgb(32, clr)))
                        g.FillRectangle(fill, sr);
                    using (var pen = new Pen(clr, i == 0 ? 2f : 1.6f))
                        g.DrawRectangle(pen, sr.X, sr.Y, sr.Width, sr.Height);
                }
                if (minX < float.MaxValue)
                {
                    string tag = $"已多选 {SelectedControls.Count} 个控件  (整体拖拽 / 顶部一键对齐与自适应 / 右侧批量改字体字号色)";
                    using (var tf = new Font("微软雅黑", 8.4f, FontStyle.Bold))
                    using (var tbg = new SolidBrush(Color.FromArgb(235, 15, 118, 110)))
                    {
                        var sz = g.MeasureString(tag, tf);
                        float tx = Math.Max(4, Math.Min(Width - sz.Width - 10, minX));
                        float ty = minY - sz.Height - 6;
                        if (ty < 4) ty = Math.Min(Height - sz.Height - 6, maxB + 4);
                        g.FillRectangle(tbg, tx, ty, sz.Width + 10, sz.Height + 2);
                        g.DrawString(tag, tf, Brushes.White, tx + 5, ty + 1);
                    }
                }
            }
            else if (SelectedControl != null && (SelectedControl.IsMainLayer || ShowCommonLayer))
            {
                var sr = CanvasRectToClient(new Rectangle(SelectedControl.Sx, SelectedControl.Sy, Math.Max(4, SelectedControl.W), Math.Max(4, SelectedControl.H)));
                bool isMain = SelectedControl.IsMainLayer;
                Color selClr = isMain ? Color.FromArgb(37, 99, 235) : Color.FromArgb(217, 119, 6);

                using (var fill = new SolidBrush(Color.FromArgb(28, selClr)))
                    g.FillRectangle(fill, sr);
                using (var pen = new Pen(selClr, 2f) { DashStyle = isMain ? DashStyle.Solid : DashStyle.Dash })
                    g.DrawRectangle(pen, sr.X, sr.Y, sr.Width, sr.Height);

                if (isMain)
                {
                    foreach (var hp in GetHandleRects(sr))
                    {
                        g.FillRectangle(Brushes.White, hp);
                        using (var hpen = new Pen(selClr, 1.5f))
                            g.DrawRectangle(hpen, hp.X, hp.Y, hp.Width, hp.Height);
                    }
                }

                // Floating tag above control
                string tag = isMain
                    ? $"{SelectedControl.CtrlName}  ({SelectedControl.Sx},{SelectedControl.Sy} · {SelectedControl.W}×{SelectedControl.H})"
                    : $"底层 W{SelectedControl.SourceWinId} · {SelectedControl.CtrlName}  (双击跳转编辑)";
                using (var tf = new Font("Segoe UI", 8.5f, FontStyle.Bold))
                using (var tbg = new SolidBrush(isMain ? Color.FromArgb(230, 15, 23, 42) : Color.FromArgb(235, 180, 83, 9)))
                {
                    var sz = g.MeasureString(tag, tf);
                    float tx = Math.Max(4, Math.Min(Width - sz.Width - 10, sr.X));
                    float ty = sr.Y - sz.Height - 6;
                    if (ty < 4) ty = sr.Bottom + 4;
                    g.FillRectangle(tbg, tx, ty, sz.Width + 8, sz.Height + 2);
                    g.DrawString(tag, tf, Brushes.White, tx + 4, ty + 1);
                }
            }

            // 5. Marquee selection box overlay
            if (_dragMode == DragMode.Marquee)
            {
                var mr = GetNormalizedRect(_marqueeStartClient, _marqueeCurrClient);
                using (var mb = new SolidBrush(Color.FromArgb(36, 37, 99, 235)))
                using (var mp = new Pen(Color.FromArgb(220, 37, 99, 235), 1.4f) { DashStyle = DashStyle.Dash })
                {
                    g.FillRectangle(mb, mr);
                    g.DrawRectangle(mp, mr);
                }
            }
        }

        private Image GetCachedImage(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            if (_imageCache.TryGetValue(path, out var existing)) return existing;
            try
            {
                // Load via byte copy so we never hold an OS file lock on the session cache file
                byte[] bytes = File.ReadAllBytes(path);
                var ms = new MemoryStream(bytes);
                var img = Image.FromStream(ms);
                _imageCache[path] = img;
                return img;
            }
            catch
            {
                _imageCache[path] = null;
                return null;
            }
        }

        private void DrawControl(Graphics g, StudioControlModel c)
        {
            var rect = new Rectangle(c.Sx, c.Sy, c.W, c.H);
            int rad = Math.Min(c.CornerRadius, Math.Min(c.W, c.H) / 2);
            string dispText = c.GetDisplayText(PreviewLang);
            string fontName = c.GetDisplayFontName(PreviewLang);
            float fontSize = c.GetDisplayFontSize(PreviewLang);
            Color textColor = ParseHexOr(c.TextColor, Color.FromArgb(15, 23, 42));

            switch (c.Type)
            {
                case "GGifPicControl":
                case "GPicControl":
                case "PictureControl":
                    {
                        var img = GetCachedImage(c.ImagePath);
                        if (img != null)
                        {
                            g.DrawImage(img, rect);
                        }
                        else
                        {
                            using (var br = new SolidBrush(Color.FromArgb(40, 148, 163, 184)))
                            using (var pen = new Pen(Color.FromArgb(100, 116, 139), 1f) { DashStyle = DashStyle.Dot })
                            {
                                g.FillRectangle(br, rect);
                                g.DrawRectangle(pen, rect);
                            }
                            DrawAlignedText(g, $"[{c.CtrlName} 图片]", "微软雅黑", 9f, Color.FromArgb(71, 85, 105), rect, 0);
                        }
                    }
                    break;

                case "GRectangleControl":
                    if (c.UseFill && TryParseHex(c.FillColor, out Color rfc))
                    {
                        using (var br = new SolidBrush(rfc))
                            FillRoundedRect(g, br, rect, rad);
                    }
                    if (c.UseBorder && c.BorderWidth > 0 && TryParseHex(c.BorderColor, out Color rbc))
                    {
                        using (var pen = new Pen(rbc, c.BorderWidth))
                            DrawRoundedRect(g, pen, rect, rad);
                    }
                    break;

                case "StaticStringControl":
                    if (c.UseFill && TryParseHex(c.FillColor, out Color sfc))
                    {
                        using (var br = new SolidBrush(sfc))
                            g.FillRectangle(br, rect);
                    }
                    if (c.UseBorder && c.BorderWidth > 0 && TryParseHex(c.BorderColor, out Color sbc))
                    {
                        using (var pen = new Pen(sbc, c.BorderWidth))
                            g.DrawRectangle(pen, rect);
                    }
                    DrawAlignedText(g, dispText, fontName, fontSize, textColor, rect, c.Align);
                    break;

                case "DigitalControl":
                    {
                        Color bg = (c.UseFill && TryParseHex(c.FillColor, out Color dfc)) ? dfc : Color.FromArgb(248, 250, 252);
                        Color bd = (c.UseBorder && TryParseHex(c.BorderColor, out Color dbc)) ? dbc : Color.FromArgb(148, 163, 184);
                        using (var br = new SolidBrush(bg))
                        using (var pen = new Pen(bd, 1.5f))
                        {
                            FillRoundedRect(g, br, rect, 4);
                            DrawRoundedRect(g, pen, rect, 4);
                        }
                        string disp = string.IsNullOrEmpty(c.BindingLabel) ? "0.00" : c.BindingLabel;
                        DrawAlignedText(g, disp, fontName, Math.Min(fontSize, 12.5f), textColor, rect, 0);
                    }
                    break;

                case "FunctionKeyControl":
                case "KeypadControl":
                    {
                        Color defBg = c.Type == "FunctionKeyControl" ? Color.FromArgb(51, 65, 85) : Color.FromArgb(15, 118, 110);
                        Color bg = (c.UseFill && TryParseHex(c.FillColor, out Color bfc)) ? bfc : defBg;
                        Color fg = textColor;
                        // Active-language visual highlight for PFW260 ZH/EN switcher pills
                        string cleanTxt = (dispText ?? "").Replace("●", "").Trim();
                        bool isZhPill = c.CtrlName == "FB_W1_ZH" || (cleanTxt == "中文" && c.Sy < 90);
                        bool isEnPill = c.CtrlName == "FB_W1_EN" || (cleanTxt.Equals("EN", StringComparison.OrdinalIgnoreCase) && c.Sy < 90);
                        if (isZhPill || isEnPill)
                        {
                            bool isActiveLang = (isZhPill && PreviewLang == 0) || (isEnPill && PreviewLang == 1);
                            if (isActiveLang && TryParseHex(c.OnFillColor, out Color actBg))
                            {
                                bg = actBg;
                                fg = Color.White;
                            }
                            else if (!isActiveLang)
                            {
                                bool lightPill = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) > 160;
                                fg = lightPill ? Color.FromArgb(100, 116, 139) : Color.FromArgb(148, 163, 184);
                            }
                        }
                        using (var br = new SolidBrush(bg))
                        using (var pen = new Pen(Darken(bg, 0.84f), 1.2f))
                        {
                            FillRoundedRect(g, br, rect, 6);
                            DrawRoundedRect(g, pen, rect, 6);
                        }
                        DrawAlignedText(g, string.IsNullOrEmpty(dispText) ? c.CtrlName : dispText, fontName, fontSize, fg, rect, c.Align);
                    }
                    break;

                case "PilotLampCommonControl":
                    {
                        Color bg = (c.UseFill && TryParseHex(c.FillColor, out Color lfc)) ? lfc : Color.FromArgb(100, 116, 139);
                        Color dotClr = TryParseHex(c.OnFillColor, out Color onc) ? onc : Color.FromArgb(34, 197, 94);
                        bool isCircle = Math.Abs(c.W - c.H) <= 6 && c.W <= 56;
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
                                using (var dot = new SolidBrush(dotClr))
                                    g.FillEllipse(dot, rect.X + 8, dotY, dotSize, dotSize);
                            }
                        }
                        Rectangle txtRect = (!isCircle && rect.Height <= 36)
                            ? new Rectangle(rect.X + 14, rect.Y, Math.Max(10, rect.Width - 16), rect.Height)
                            : rect;
                        DrawAlignedText(g, string.IsNullOrEmpty(dispText) ? c.BindingLabel : dispText, fontName, fontSize, textColor, txtRect, 0);
                    }
                    break;

                case "AlarmDisPlayControl":
                    {
                        bool darkBg = (0.299 * CanvasBgColor.R + 0.587 * CanvasBgColor.G + 0.114 * CanvasBgColor.B) < 95.0;
                        Color almBg = darkBg ? Color.FromArgb(30, 20, 34) : Color.White;
                        Color almHdr = darkBg ? Color.FromArgb(42, 24, 42) : Color.FromArgb(241, 245, 249);
                        Color almBdr = darkBg ? Color.FromArgb(244, 63, 94) : Color.FromArgb(203, 213, 225);
                        Color almTxt = darkBg ? Color.FromArgb(251, 113, 133) : Color.FromArgb(185, 28, 28);
                        using (var br = new SolidBrush(almBg))
                        using (var hdr = new SolidBrush(almHdr))
                        using (var pen = new Pen(almBdr, 1.2f))
                        {
                            g.FillRectangle(br, rect);
                            g.FillRectangle(hdr, rect.X, rect.Y, rect.Width, Math.Min(28, rect.Height));
                            g.DrawRectangle(pen, rect);
                            g.DrawLine(pen, rect.X, rect.Y + Math.Min(28, rect.Height), rect.Right, rect.Y + Math.Min(28, rect.Height));
                        }
                        string title = !string.IsNullOrWhiteSpace(dispText) ? dispText : (PreviewLang == 1 ? "[Alarm Display Table]" : "[实时报警信息栏]");
                        DrawAlignedText(g, title, fontName, Math.Min(fontSize, 11.5f), almTxt, new Rectangle(rect.X, rect.Y, rect.Width, Math.Min(28, rect.Height)), 0);
                        if (rect.Height > 44)
                            DrawAlignedText(g, PreviewLang == 1 ? "Time | Group | Level | Message" : "时间  |  组别  |  等级  |  报警内容", fontName, 9.2f, almTxt, new Rectangle(rect.X + 4, rect.Y + 30, Math.Max(10, rect.Width - 8), rect.Height - 34), 0);
                    }
                    break;

                case "ClockBubbleControl":
                case "DateBubbleControl":
                    DrawAlignedText(g, c.Type == "ClockBubbleControl" ? "12:00:00" : "2026/12/25", fontName, fontSize, textColor, rect, 0);
                    break;

                default:
                    using (var br = new SolidBrush(Color.FromArgb(45, 148, 163, 184)))
                    using (var pen = new Pen(Color.FromArgb(100, 116, 139), 1f) { DashStyle = DashStyle.Dot })
                    {
                        g.FillRectangle(br, rect);
                        g.DrawRectangle(pen, rect);
                    }
                    DrawAlignedText(g, $"[{c.Type}]", "微软雅黑", 9f, Color.FromArgb(51, 65, 85), rect, 0);
                    break;
            }
        }

        // ---- Mouse & Keyboard Direct Manipulation ----

        private static RectangleF[] GetHandleRects(RectangleF r)
        {
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            float s = HandleHalf * 2;
            return new[]
            {
                new RectangleF(r.Left - HandleHalf, r.Top - HandleHalf, s, s),      // 0: TL
                new RectangleF(cx - HandleHalf, r.Top - HandleHalf, s, s),          // 1: T
                new RectangleF(r.Right - HandleHalf, r.Top - HandleHalf, s, s),     // 2: TR
                new RectangleF(r.Right - HandleHalf, cy - HandleHalf, s, s),        // 3: R
                new RectangleF(r.Right - HandleHalf, r.Bottom - HandleHalf, s, s),  // 4: BR
                new RectangleF(cx - HandleHalf, r.Bottom - HandleHalf, s, s),       // 5: B
                new RectangleF(r.Left - HandleHalf, r.Bottom - HandleHalf, s, s),   // 6: BL
                new RectangleF(r.Left - HandleHalf, cy - HandleHalf, s, s)          // 7: L
            };
        }

        private DragMode HitTestHandles(Point clientPt)
        {
            if (SelectedControls.Count > 1 || SelectedControl == null || !SelectedControl.IsMainLayer) return DragMode.None;
            ComputeViewport();
            var sr = CanvasRectToClient(new Rectangle(SelectedControl.Sx, SelectedControl.Sy, Math.Max(4, SelectedControl.W), Math.Max(4, SelectedControl.H)));
            var handles = GetHandleRects(sr);
            DragMode[] modes = { DragMode.ResizeTL, DragMode.ResizeT, DragMode.ResizeTR, DragMode.ResizeR, DragMode.ResizeBR, DragMode.ResizeB, DragMode.ResizeBL, DragMode.ResizeL };
            for (int i = 0; i < handles.Length; i++)
            {
                var expanded = RectangleF.Inflate(handles[i], 3, 3);
                if (expanded.Contains(clientPt)) return modes[i];
            }
            return DragMode.None;
        }

        private StudioControlModel HitTestControl(Point canvasPt, bool cycleIfSelected)
        {
            var hits = ControlsList
                .Where(c => !c.IsHidden && c.W > 0 && c.H > 0 && (c.IsMainLayer || ShowCommonLayer))
                .Where(c => canvasPt.X >= c.Sx && canvasPt.X <= c.Sx + c.W && canvasPt.Y >= c.Sy && canvasPt.Y <= c.Sy + c.H)
                .OrderByDescending(c => c.IsMainLayer ? 1 : 0)
                .ThenBy(c => c.Type == "GRectangleControl" || c.Type == "GGifPicControl" ? 1 : 0)
                .ThenBy(c => (long)c.W * c.H)
                .ToList();

            if (hits.Count == 0) return null;
            if (cycleIfSelected && SelectedControl != null)
            {
                int idx = hits.IndexOf(SelectedControl);
                if (idx >= 0 && hits.Count > 1) return hits[(idx + 1) % hits.Count];
            }
            return hits[0];
        }

        private static Rectangle GetNormalizedRect(Point a, Point b)
            => new Rectangle(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button != MouseButtons.Left) return;

            var handleMode = HitTestHandles(e.Location);
            var canvasPt = ClientToCanvas(e.Location);

            if (handleMode != DragMode.None && SelectedControl != null && SelectedControl.IsMainLayer && SelectedControls.Count <= 1)
            {
                _dragMode = handleMode;
                _dragStartCanvas = canvasPt;
                _origSx = SelectedControl.Sx; _origSy = SelectedControl.Sy;
                _origW = SelectedControl.W; _origH = SelectedControl.H;
                _dragMoved = false;
                Capture = true;
                return;
            }

            bool ctrlHeld = (ModifierKeys & Keys.Control) == Keys.Control;
            bool shiftHeld = (ModifierKeys & Keys.Shift) == Keys.Shift;
            bool altHeld = (ModifierKeys & Keys.Alt) == Keys.Alt;

            // Shift+Drag always starts marquee box-select (even on top of cards/backgrounds!)
            if (shiftHeld)
            {
                _dragMode = DragMode.Marquee;
                _marqueeStartClient = e.Location;
                _marqueeCurrClient = e.Location;
                Capture = true;
                Invalidate();
                return;
            }

            var hit = HitTestControl(canvasPt, altHeld);

            // Empty canvas or large background card click-drag -> Marquee box-select!
            if (hit == null || (!ctrlHeld && !hit.IsMainLayer))
            {
                if (hit != null && !hit.IsMainLayer)
                {
                    SelectedControls.Clear();
                    SelectedControl = hit;
                    SelectedControls.Add(hit);
                    ControlSelected?.Invoke(hit);
                    SelectionChanged?.Invoke(new List<StudioControlModel>(SelectedControls));
                    Invalidate();
                    return;
                }
                _dragMode = DragMode.Marquee;
                _marqueeStartClient = e.Location;
                _marqueeCurrClient = e.Location;
                Capture = true;
                if (!ctrlHeld)
                {
                    SelectedControls.Clear();
                    SelectedControl = null;
                    ControlSelected?.Invoke(null);
                    SelectionChanged?.Invoke(new List<StudioControlModel>());
                }
                Invalidate();
                return;
            }

            if (ctrlHeld)
            {
                // Ctrl+Click toggles membership in multi-selection (main-layer controls only)
                if (hit.IsMainLayer)
                {
                    // Remove any non-main items first
                    SelectedControls.RemoveAll(c => !c.IsMainLayer);
                    if (SelectedControls.Contains(hit))
                        SelectedControls.Remove(hit);
                    else
                        SelectedControls.Add(hit);
                    SelectedControl = SelectedControls.Count > 0 ? SelectedControls[SelectedControls.Count - 1] : null;
                    ControlSelected?.Invoke(SelectedControl);
                    SelectionChanged?.Invoke(new List<StudioControlModel>(SelectedControls));
                    Invalidate();
                }
                return;
            }

            // Clicking an already-selected item inside a multi-selection keeps the group selected for group dragging!
            if (!SelectedControls.Contains(hit))
            {
                SelectedControls.Clear();
                SelectedControls.Add(hit);
                SelectedControl = hit;
                ControlSelected?.Invoke(hit);
                SelectionChanged?.Invoke(new List<StudioControlModel>(SelectedControls));
                Invalidate();
            }
            else
            {
                SelectedControl = hit;
            }

            if (hit.IsMainLayer)
            {
                _dragMode = DragMode.Move;
                _dragStartCanvas = canvasPt;
                _origSx = hit.Sx; _origSy = hit.Sy;
                _origW = hit.W; _origH = hit.H;
                _groupOrigGeom.Clear();
                foreach (var sc in SelectedControls.Where(c => c.IsMainLayer))
                    _groupOrigGeom.Add(Tuple.Create(sc, sc.Sx, sc.Sy, sc.W, sc.H));
                _dragMoved = false;
                Capture = true;
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            var hit = HitTestControl(ClientToCanvas(e.Location), false);
            if (hit != null && !hit.IsMainLayer && hit.SourceWinId > 0)
            {
                LayerControlDoubleClicked?.Invoke(hit.SourceWinId, hit.CtrlName);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragMode == DragMode.Marquee)
            {
                _marqueeCurrClient = e.Location;
                Invalidate();
                return;
            }

            var canvasPt = ClientToCanvas(e.Location);

            if (_dragMode == DragMode.Move && _groupOrigGeom.Count > 1)
            {
                int dx = canvasPt.X - _dragStartCanvas.X;
                int dy = canvasPt.Y - _dragStartCanvas.Y;
                int snap = (ModifierKeys & Keys.Alt) == Keys.Alt ? 1 : Math.Max(1, SnapGrid);
                bool anyChanged = false;
                foreach (var item in _groupOrigGeom)
                {
                    int nsx = SnapVal(item.Item2 + dx, snap);
                    int nsy = SnapVal(item.Item3 + dy, snap);
                    if (nsx != item.Item1.Sx || nsy != item.Item1.Sy)
                    {
                        item.Item1.Sx = nsx;
                        item.Item1.Sy = nsy;
                        anyChanged = true;
                    }
                }
                if (anyChanged)
                {
                    _dragMoved = true;
                    Invalidate();
                }
                return;
            }

            if (_dragMode != DragMode.None && SelectedControl != null)
            {
                int dx = canvasPt.X - _dragStartCanvas.X;
                int dy = canvasPt.Y - _dragStartCanvas.Y;
                int snap = (ModifierKeys & Keys.Alt) == Keys.Alt ? 1 : Math.Max(1, SnapGrid);

                int nsx = _origSx, nsy = _origSy, nw = _origW, nh = _origH;
                switch (_dragMode)
                {
                    case DragMode.Move:
                        nsx = SnapVal(_origSx + dx, snap);
                        nsy = SnapVal(_origSy + dy, snap);
                        break;
                    case DragMode.ResizeR:
                        nw = Math.Max(8, SnapVal(_origW + dx, snap));
                        break;
                    case DragMode.ResizeB:
                        nh = Math.Max(8, SnapVal(_origH + dy, snap));
                        break;
                    case DragMode.ResizeBR:
                        nw = Math.Max(8, SnapVal(_origW + dx, snap));
                        nh = Math.Max(8, SnapVal(_origH + dy, snap));
                        break;
                    case DragMode.ResizeL:
                        nsx = Math.Min(_origSx + _origW - 8, SnapVal(_origSx + dx, snap));
                        nw = (_origSx + _origW) - nsx;
                        break;
                    case DragMode.ResizeT:
                        nsy = Math.Min(_origSy + _origH - 8, SnapVal(_origSy + dy, snap));
                        nh = (_origSy + _origH) - nsy;
                        break;
                    case DragMode.ResizeTL:
                        nsx = Math.Min(_origSx + _origW - 8, SnapVal(_origSx + dx, snap));
                        nsy = Math.Min(_origSy + _origH - 8, SnapVal(_origSy + dy, snap));
                        nw = (_origSx + _origW) - nsx;
                        nh = (_origSy + _origH) - nsy;
                        break;
                    case DragMode.ResizeTR:
                        nsy = Math.Min(_origSy + _origH - 8, SnapVal(_origSy + dy, snap));
                        nh = (_origSy + _origH) - nsy;
                        nw = Math.Max(8, SnapVal(_origW + dx, snap));
                        break;
                    case DragMode.ResizeBL:
                        nsx = Math.Min(_origSx + _origW - 8, SnapVal(_origSx + dx, snap));
                        nw = (_origSx + _origW) - nsx;
                        nh = Math.Max(8, SnapVal(_origH + dy, snap));
                        break;
                }

                if (nsx != SelectedControl.Sx || nsy != SelectedControl.Sy || nw != SelectedControl.W || nh != SelectedControl.H)
                {
                    SelectedControl.Sx = nsx;
                    SelectedControl.Sy = nsy;
                    SelectedControl.W = nw;
                    SelectedControl.H = nh;
                    _dragMoved = true;
                    ControlGeometryChanging?.Invoke(SelectedControl);
                    Invalidate();
                }
                return;
            }

            // Update cursor for handles or hover
            var hm = HitTestHandles(e.Location);
            if (hm != DragMode.None)
            {
                Cursor = CursorForMode(hm);
                return;
            }

            var hov = HitTestControl(canvasPt, false);
            if (hov != HoveredControl)
            {
                HoveredControl = hov;
                Invalidate();
            }
            Cursor = hov != null ? (hov.IsMainLayer ? Cursors.SizeAll : Cursors.Hand) : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragMode == DragMode.Marquee)
            {
                Capture = false;
                _dragMode = DragMode.None;
                var mrClient = GetNormalizedRect(_marqueeStartClient, _marqueeCurrClient);
                if (mrClient.Width >= 4 || mrClient.Height >= 4)
                {
                    var p1 = ClientToCanvas(new Point(mrClient.Left, mrClient.Top));
                    var p2 = ClientToCanvas(new Point(mrClient.Right, mrClient.Bottom));
                    var mrCanvas = new Rectangle(Math.Min(p1.X, p2.X), Math.Min(p1.Y, p2.Y), Math.Abs(p2.X - p1.X), Math.Abs(p2.Y - p1.Y));
                    bool addToSel = (ModifierKeys & Keys.Control) == Keys.Control;
                    if (!addToSel) SelectedControls.Clear();
                    foreach (var c in ControlsList.Where(x => x.IsMainLayer && !x.IsHidden && x.W > 0 && x.H > 0))
                    {
                        // Exclude full-page/giant background containers from accidental marquee capture unless fully enclosed
                        var cr = new Rectangle(c.Sx, c.Sy, c.W, c.H);
                        bool isBgLike = (c.Type == "GRectangleControl" || c.Type == "GGifPicControl") && (c.W * c.H > 90000);
                        bool matched = isBgLike ? mrCanvas.Contains(cr) : mrCanvas.IntersectsWith(cr);
                        if (matched && !SelectedControls.Contains(c))
                            SelectedControls.Add(c);
                    }
                    SelectedControl = SelectedControls.Count > 0 ? SelectedControls[0] : null;
                    ControlSelected?.Invoke(SelectedControl);
                    SelectionChanged?.Invoke(new List<StudioControlModel>(SelectedControls));
                }
                Invalidate();
                return;
            }

            if (_dragMode != DragMode.None)
            {
                Capture = false;
                bool moved = _dragMoved;
                var mode = _dragMode;
                _dragMode = DragMode.None;
                _dragMoved = false;

                if (moved)
                {
                    if (mode == DragMode.Move && _groupOrigGeom.Count > 1)
                    {
                        MultiGeometryCommitted?.Invoke(new List<Tuple<StudioControlModel, int, int, int, int>>(_groupOrigGeom));
                    }
                    else if (SelectedControl != null)
                    {
                        ControlGeometryCommitted?.Invoke(SelectedControl, _origSx, _origSy, _origW, _origH);
                    }
                }
                _groupOrigGeom.Clear();
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            var k = keyData & Keys.KeyCode;
            if (k == Keys.Up || k == Keys.Down || k == Keys.Left || k == Keys.Right) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            var mainSelected = SelectedControls.Where(c => c.IsMainLayer).ToList();
            if (mainSelected.Count == 0 && SelectedControl != null && SelectedControl.IsMainLayer)
                mainSelected.Add(SelectedControl);
            if (mainSelected.Count == 0) return;

            int step = e.Shift ? 5 : 1;
            int dx = 0, dy = 0;
            if (e.KeyCode == Keys.Left) dx = -step;
            else if (e.KeyCode == Keys.Right) dx = step;
            else if (e.KeyCode == Keys.Up) dy = -step;
            else if (e.KeyCode == Keys.Down) dy = step;
            if (dx == 0 && dy == 0) return;

            e.Handled = true;
            if (mainSelected.Count == 1)
            {
                var sc = mainSelected[0];
                int ox = sc.Sx, oy = sc.Sy, ow = sc.W, oh = sc.H;
                sc.Sx += dx; sc.Sy += dy;
                Invalidate();
                ControlGeometryChanging?.Invoke(sc);
                ControlGeometryCommitted?.Invoke(sc, ox, oy, ow, oh);
            }
            else
            {
                var snapshot = new List<Tuple<StudioControlModel, int, int, int, int>>();
                foreach (var sc in mainSelected)
                {
                    snapshot.Add(Tuple.Create(sc, sc.Sx, sc.Sy, sc.W, sc.H));
                    sc.Sx += dx; sc.Sy += dy;
                }
                Invalidate();
                MultiGeometryCommitted?.Invoke(snapshot);
            }
        }

        private static int SnapVal(int v, int snap) => snap <= 1 ? v : (int)Math.Round(v / (double)snap) * snap;

        private static Cursor CursorForMode(DragMode m)
        {
            switch (m)
            {
                case DragMode.ResizeTL:
                case DragMode.ResizeBR: return Cursors.SizeNWSE;
                case DragMode.ResizeTR:
                case DragMode.ResizeBL: return Cursors.SizeNESW;
                case DragMode.ResizeT:
                case DragMode.ResizeB: return Cursors.SizeNS;
                case DragMode.ResizeL:
                case DragMode.ResizeR: return Cursors.SizeWE;
                default: return Cursors.Default;
            }
        }

        // ---- GDI+ Helpers ----

        private static void DrawAlignedText(Graphics g, string text, string fontName, float fontSize, Color color, Rectangle rect, int align)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (var font = CreateSafeFont(fontName, fontSize))
            using (var br = new SolidBrush(color))
            using (var sf = new StringFormat())
            {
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
            int d = Math.Max(2, radius * 2);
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

        private static Color ParseHexOr(string s, Color fallback) => TryParseHex(s, out Color c) ? c : fallback;

        public static bool TryParseHex(string s, out Color c)
        {
            c = Color.Empty;
            if (string.IsNullOrWhiteSpace(s)) return false;
            string t = s.Trim();
            if (!t.StartsWith("#") || t.Length != 7) return false;
            try
            {
                c = Color.FromArgb(
                    Convert.ToInt32(t.Substring(1, 2), 16),
                    Convert.ToInt32(t.Substring(3, 2), 16),
                    Convert.ToInt32(t.Substring(5, 2), 16));
                return true;
            }
            catch { return false; }
        }
    }
}
