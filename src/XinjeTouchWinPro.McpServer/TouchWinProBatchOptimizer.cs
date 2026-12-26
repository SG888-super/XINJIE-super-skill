using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace XinjeTouchWinPro.McpServer
{
    /// <summary>
    /// Reusable industrial theme specification for TouchWin Pro (.xjp) multi-style generation.
    /// Encapsulates palette, native SVG widget skins, corner/border geometry, semantic colors, and backdrop style.
    /// </summary>
    public sealed class HmiThemeProfile
    {
        public string Id;
        public string DisplayNameZh;
        public string DisplayNameEn;
        public bool IsDarkCanvas;
        public bool IsLightHeader;

        // Canvas & Surface colors (#RRGGBB)
        public string CanvasBgHex;
        public string HeaderBgHex;
        public string SidebarBgHex;
        public string CardBgHex;
        public string CardBorderHex;
        public string DarkCardBgHex;
        public string DarkCardBorderHex;
        public string CalloutBgHex;
        public string CalloutAmberBgHex;
        public string AccentPrimaryHex;
        public string AccentPrimaryPressHex;
        public string AccentGlowHex;
        public string AccentAmberHex;
        public string AccentTealHex;

        // Typography colors
        public string TextPrimaryHex;
        public string TextSubHex;
        public string TextOnDarkHex;
        public string TextSubOnDarkHex;
        public string AccentTitlePrimaryHex;
        public string AccentTitleAmberHex;

        // Numeric box (DigitalControl) colors
        public string InputBgHex;
        public string InputBorderHex;
        public string InputTextHex;
        public string ReadOnlyBgHex;
        public string ReadOnlyBorderHex;
        public string ReadOnlyTextHex;

        // Navigation & Semantic Button colors (normal, pressed)
        public string NavInactiveBgHex;
        public string NavInactiveTextHex;
        public string NavActiveBgHex;
        public string NavActivePressHex;
        public string BtnStartHex, BtnStartPressHex;
        public string BtnStopHex, BtnStopPressHex;
        public string BtnResetHex, BtnResetPressHex;
        public string BtnTeachHex, BtnTeachPressHex;
        public string BtnMotionHex, BtnMotionPressHex;
        public string BtnSecondaryHex, BtnSecondaryPressHex;
        public string BtnPrimaryHex, BtnPrimaryPressHex;

        // Lamp colors
        public string LampOffHex, LampOffTextHex;
        public string LampAlertOffHex, LampAlertOffTextHex;
        public string LampOnGreenHex, LampOnAmberHex, LampOnRedHex;

        // Native TouchWin Pro SVG skins & Card geometry
        public string ButtonNormalSvg;
        public string ButtonPressedSvg;
        public string PillNormalSvg;
        public string PillPressedSvg;
        public string DataBoxSvg;
        public string CircleLedNormalSvg;
        public string CircleLedPressedSvg;
        public int CardCornerRadius;
        public int CardBorderWidth;
        public int HeaderAccentHeight;

        public static HmiThemeProfile Resolve(string themeName)
        {
            string key = (themeName ?? "nordic-scada-teal").Trim().ToLowerInvariant();
            if (key == "cyber-dark-cockpit" || key == "dark" || key == "cyber-dark" || key == "scada-dark")
                return CyberDarkCockpit();
            if (key == "siemens-precision-steel" || key == "siemens" || key == "steel" || key == "cnc-steel" || key == "industrial-steel")
                return SiemensPrecisionSteel();
            if (key == "apple-porcelain-light" || key == "porcelain" || key == "apple-light" || key == "minimal-white" || key == "light")
                return ApplePorcelainLight();
            if (key == "obsidian-gold-luxury" || key == "obsidian-gold" || key == "black-gold" || key == "luxury" || key == "gold")
                return ObsidianGoldLuxury();
            return NordicScadaTeal();
        }

        public static HmiThemeProfile NordicScadaTeal() => new HmiThemeProfile
        {
            Id = "nordic-scada-teal",
            DisplayNameZh = "北欧青绿极简白",
            DisplayNameEn = "Nordic SCADA Teal",
            IsDarkCanvas = false,
            CanvasBgHex = "#F1F5F9",
            HeaderBgHex = "#1E293B",
            SidebarBgHex = "#1E293B",
            CardBgHex = "#FFFFFF",
            CardBorderHex = "#CBD5E1",
            DarkCardBgHex = "#1E293B",
            DarkCardBorderHex = "#334155",
            CalloutBgHex = "#ECFDF5",
            CalloutAmberBgHex = "#FFFBEB",
            AccentPrimaryHex = "#0F766E",
            AccentPrimaryPressHex = "#115E59",
            AccentGlowHex = "#2DD4BF",
            AccentAmberHex = "#D97706",
            AccentTealHex = "#0D9488",
            TextPrimaryHex = "#0F172A",
            TextSubHex = "#475569",
            TextOnDarkHex = "#F8FAFC",
            TextSubOnDarkHex = "#CBD5E1",
            AccentTitlePrimaryHex = "#0F766E",
            AccentTitleAmberHex = "#B45309",
            InputBgHex = "#FFFFFF",
            InputBorderHex = "#0D9488",
            InputTextHex = "#0F172A",
            ReadOnlyBgHex = "#F8FAFC",
            ReadOnlyBorderHex = "#CBD5E1",
            ReadOnlyTextHex = "#0F172A",
            NavInactiveBgHex = "#2D3841",
            NavInactiveTextHex = "#E2E8F0",
            NavActiveBgHex = "#0F766E",
            NavActivePressHex = "#115E59",
            BtnStartHex = "#059669", BtnStartPressHex = "#065F46",
            BtnStopHex = "#DC2626", BtnStopPressHex = "#7F1D1D",
            BtnResetHex = "#D97706", BtnResetPressHex = "#92400E",
            BtnTeachHex = "#0D9488", BtnTeachPressHex = "#115E59",
            BtnMotionHex = "#0284C7", BtnMotionPressHex = "#075985",
            BtnSecondaryHex = "#475569", BtnSecondaryPressHex = "#1E293B",
            BtnPrimaryHex = "#2563EB", BtnPrimaryPressHex = "#1E3A8A",
            LampOffHex = "#64748B", LampOffTextHex = "#FFFFFF",
            LampAlertOffHex = "#CBD5E1", LampAlertOffTextHex = "#334155",
            LampOnGreenHex = "#10B981", LampOnAmberHex = "#F59E0B", LampOnRedHex = "#EF4444",
            ButtonNormalSvg = TouchWinProControlFactory.FlatButtonNormalSvg,
            ButtonPressedSvg = TouchWinProControlFactory.FlatButtonPressedSvg,
            PillNormalSvg = TouchWinProControlFactory.FlatPillNormalSvg,
            PillPressedSvg = TouchWinProControlFactory.FlatPillPressedSvg,
            DataBoxSvg = TouchWinProControlFactory.FlatDataBoxSvg,
            CircleLedNormalSvg = TouchWinProControlFactory.CircularLedNormalSvg,
            CircleLedPressedSvg = TouchWinProControlFactory.CircularLedPressedSvg,
            CardCornerRadius = 10,
            CardBorderWidth = 1,
            HeaderAccentHeight = 3
        };

        public static HmiThemeProfile CyberDarkCockpit() => new HmiThemeProfile
        {
            Id = "cyber-dark-cockpit",
            DisplayNameZh = "深空暗夜智控舱",
            DisplayNameEn = "Cyber Dark Cockpit",
            IsDarkCanvas = true,
            CanvasBgHex = "#0B1120",
            HeaderBgHex = "#020617",
            SidebarBgHex = "#060D1C",
            CardBgHex = "#131D31",
            CardBorderHex = "#263B59",
            DarkCardBgHex = "#0A101D",
            DarkCardBorderHex = "#0E7490",
            CalloutBgHex = "#11283B",
            CalloutAmberBgHex = "#2B2113",
            AccentPrimaryHex = "#0891B2",
            AccentPrimaryPressHex = "#155E75",
            AccentGlowHex = "#22D3EE",
            AccentAmberHex = "#F59E0B",
            AccentTealHex = "#06B6D4",
            TextPrimaryHex = "#F1F5F9",
            TextSubHex = "#94A3B8",
            TextOnDarkHex = "#F8FAFC",
            TextSubOnDarkHex = "#94A3B8",
            AccentTitlePrimaryHex = "#22D3EE",
            AccentTitleAmberHex = "#FBBF24",
            InputBgHex = "#0F172A",
            InputBorderHex = "#22D3EE",
            InputTextHex = "#E0F2FE",
            ReadOnlyBgHex = "#1E293B",
            ReadOnlyBorderHex = "#334155",
            ReadOnlyTextHex = "#F8FAFC",
            NavInactiveBgHex = "#172338",
            NavInactiveTextHex = "#CBD5E1",
            NavActiveBgHex = "#0891B2",
            NavActivePressHex = "#155E75",
            BtnStartHex = "#10B981", BtnStartPressHex = "#047857",
            BtnStopHex = "#F43F5E", BtnStopPressHex = "#9F1239",
            BtnResetHex = "#F59E0B", BtnResetPressHex = "#B45309",
            BtnTeachHex = "#06B6D4", BtnTeachPressHex = "#0E7490",
            BtnMotionHex = "#0284C7", BtnMotionPressHex = "#0369A1",
            BtnSecondaryHex = "#334155", BtnSecondaryPressHex = "#1E293B",
            BtnPrimaryHex = "#4F46E5", BtnPrimaryPressHex = "#3730A3",
            LampOffHex = "#334155", LampOffTextHex = "#E2E8F0",
            LampAlertOffHex = "#1E293B", LampAlertOffTextHex = "#CBD5E1",
            LampOnGreenHex = "#10B981", LampOnAmberHex = "#F59E0B", LampOnRedHex = "#F43F5E",
            ButtonNormalSvg = TouchWinProControlFactory.FlatButtonNormalSvg,
            ButtonPressedSvg = TouchWinProControlFactory.FlatButtonPressedSvg,
            PillNormalSvg = TouchWinProControlFactory.FlatPillNormalSvg,
            PillPressedSvg = TouchWinProControlFactory.FlatPillPressedSvg,
            DataBoxSvg = TouchWinProControlFactory.FlatDataBoxSvg,
            CircleLedNormalSvg = TouchWinProControlFactory.CircularLedNormalSvg,
            CircleLedPressedSvg = TouchWinProControlFactory.CircularLedPressedSvg,
            CardCornerRadius = 10,
            CardBorderWidth = 1,
            HeaderAccentHeight = 3
        };

        public static HmiThemeProfile SiemensPrecisionSteel() => new HmiThemeProfile
        {
            Id = "siemens-precision-steel",
            DisplayNameZh = "德系精工冷钢",
            DisplayNameEn = "Siemens Precision Steel",
            IsDarkCanvas = false,
            CanvasBgHex = "#DCE3EC",
            HeaderBgHex = "#0F2942",
            SidebarBgHex = "#0F2942",
            CardBgHex = "#F8FAFC",
            CardBorderHex = "#94A3B8",
            DarkCardBgHex = "#102A43",
            DarkCardBorderHex = "#243B53",
            CalloutBgHex = "#EFF6FF",
            CalloutAmberBgHex = "#FFF7ED",
            AccentPrimaryHex = "#EA580C",
            AccentPrimaryPressHex = "#9A3412",
            AccentGlowHex = "#FB923C",
            AccentAmberHex = "#EA580C",
            AccentTealHex = "#1D4ED8",
            TextPrimaryHex = "#0F172A",
            TextSubHex = "#334155",
            TextOnDarkHex = "#F8FAFC",
            TextSubOnDarkHex = "#CBD5E1",
            AccentTitlePrimaryHex = "#1D4ED8",
            AccentTitleAmberHex = "#C2410C",
            InputBgHex = "#FFFFFF",
            InputBorderHex = "#2563EB",
            InputTextHex = "#0F172A",
            ReadOnlyBgHex = "#E2E8F0",
            ReadOnlyBorderHex = "#64748B",
            ReadOnlyTextHex = "#0F172A",
            NavInactiveBgHex = "#1B3A57",
            NavInactiveTextHex = "#E2E8F0",
            NavActiveBgHex = "#EA580C",
            NavActivePressHex = "#9A3412",
            BtnStartHex = "#15803D", BtnStartPressHex = "#14532D",
            BtnStopHex = "#B91C1C", BtnStopPressHex = "#7F1D1D",
            BtnResetHex = "#D97706", BtnResetPressHex = "#92400E",
            BtnTeachHex = "#1D4ED8", BtnTeachPressHex = "#1E3A8A",
            BtnMotionHex = "#0369A1", BtnMotionPressHex = "#0C4A6E",
            BtnSecondaryHex = "#334155", BtnSecondaryPressHex = "#1E293B",
            BtnPrimaryHex = "#1D4ED8", BtnPrimaryPressHex = "#1E3A8A",
            LampOffHex = "#475569", LampOffTextHex = "#FFFFFF",
            LampAlertOffHex = "#CBD5E1", LampAlertOffTextHex = "#1E293B",
            LampOnGreenHex = "#16A34A", LampOnAmberHex = "#EA580C", LampOnRedHex = "#DC2626",
            ButtonNormalSvg = @"Resource\Pic\Button\Flat\button_18_a.svg",
            ButtonPressedSvg = @"Resource\Pic\Button\Flat\button_18_b.svg",
            PillNormalSvg = @"Resource\Pic\Button\Flat\button_18_a.svg",
            PillPressedSvg = @"Resource\Pic\Button\Flat\button_18_b.svg",
            DataBoxSvg = @"Resource\Pic\Data\data_17.svg",
            CircleLedNormalSvg = TouchWinProControlFactory.CircularLedNormalSvg,
            CircleLedPressedSvg = TouchWinProControlFactory.CircularLedPressedSvg,
            CardCornerRadius = 4,
            CardBorderWidth = 2,
            HeaderAccentHeight = 4
        };

        public static HmiThemeProfile ApplePorcelainLight() => new HmiThemeProfile
        {
            Id = "apple-porcelain-light",
            DisplayNameZh = "极简瓷白轻奢风",
            DisplayNameEn = "Apple Porcelain Minimal",
            IsDarkCanvas = false,
            IsLightHeader = true,
            CanvasBgHex = "#F8FAFC",
            HeaderBgHex = "#FFFFFF",
            SidebarBgHex = "#EFF3F8",
            CardBgHex = "#FFFFFF",
            CardBorderHex = "#E2E8F0",
            DarkCardBgHex = "#1E293B",
            DarkCardBorderHex = "#334155",
            CalloutBgHex = "#EFF6FF",
            CalloutAmberBgHex = "#FFFBEB",
            AccentPrimaryHex = "#2563EB",
            AccentPrimaryPressHex = "#1D4ED8",
            AccentGlowHex = "#60A5FA",
            AccentAmberHex = "#D97706",
            AccentTealHex = "#0EA5E9",
            TextPrimaryHex = "#0F172A",
            TextSubHex = "#64748B",
            TextOnDarkHex = "#F8FAFC",
            TextSubOnDarkHex = "#CBD5E1",
            AccentTitlePrimaryHex = "#2563EB",
            AccentTitleAmberHex = "#B45309",
            InputBgHex = "#FFFFFF",
            InputBorderHex = "#3B82F6",
            InputTextHex = "#0F172A",
            ReadOnlyBgHex = "#F1F5F9",
            ReadOnlyBorderHex = "#E2E8F0",
            ReadOnlyTextHex = "#1E293B",
            NavInactiveBgHex = "#FFFFFF",
            NavInactiveTextHex = "#334155",
            NavActiveBgHex = "#2563EB",
            NavActivePressHex = "#1D4ED8",
            BtnStartHex = "#10B981", BtnStartPressHex = "#059669",
            BtnStopHex = "#EF4444", BtnStopPressHex = "#B91C1C",
            BtnResetHex = "#F59E0B", BtnResetPressHex = "#B45309",
            BtnTeachHex = "#0EA5E9", BtnTeachPressHex = "#0369A1",
            BtnMotionHex = "#3B82F6", BtnMotionPressHex = "#1D4ED8",
            BtnSecondaryHex = "#475569", BtnSecondaryPressHex = "#334155",
            BtnPrimaryHex = "#2563EB", BtnPrimaryPressHex = "#1E40AF",
            LampOffHex = "#64748B", LampOffTextHex = "#FFFFFF",
            LampAlertOffHex = "#E2E8F0", LampAlertOffTextHex = "#334155",
            LampOnGreenHex = "#10B981", LampOnAmberHex = "#F59E0B", LampOnRedHex = "#EF4444",
            ButtonNormalSvg = TouchWinProControlFactory.FlatButtonNormalSvg,
            ButtonPressedSvg = TouchWinProControlFactory.FlatButtonPressedSvg,
            PillNormalSvg = TouchWinProControlFactory.FlatPillNormalSvg,
            PillPressedSvg = TouchWinProControlFactory.FlatPillPressedSvg,
            DataBoxSvg = TouchWinProControlFactory.FlatDataBoxSvg,
            CircleLedNormalSvg = TouchWinProControlFactory.CircularLedNormalSvg,
            CircleLedPressedSvg = TouchWinProControlFactory.CircularLedPressedSvg,
            CardCornerRadius = 12,
            CardBorderWidth = 1,
            HeaderAccentHeight = 2
        };

        public static HmiThemeProfile ObsidianGoldLuxury() => new HmiThemeProfile
        {
            Id = "obsidian-gold-luxury",
            DisplayNameZh = "黑曜熔金旗舰风",
            DisplayNameEn = "Obsidian Gold Flagship",
            IsDarkCanvas = true,
            IsLightHeader = false,
            CanvasBgHex = "#111216",
            HeaderBgHex = "#090A0D",
            SidebarBgHex = "#0C0D11",
            CardBgHex = "#1A1C23",
            CardBorderHex = "#323644",
            DarkCardBgHex = "#121318",
            DarkCardBorderHex = "#B45309",
            CalloutBgHex = "#22201A",
            CalloutAmberBgHex = "#2B2012",
            AccentPrimaryHex = "#D97706",
            AccentPrimaryPressHex = "#92400E",
            AccentGlowHex = "#FBBF24",
            AccentAmberHex = "#F59E0B",
            AccentTealHex = "#10B981",
            TextPrimaryHex = "#F5F5F4",
            TextSubHex = "#A8A29E",
            TextOnDarkHex = "#FAFAF9",
            TextSubOnDarkHex = "#A8A29E",
            AccentTitlePrimaryHex = "#FBBF24",
            AccentTitleAmberHex = "#F59E0B",
            InputBgHex = "#111216",
            InputBorderHex = "#D97706",
            InputTextHex = "#FEF3C7",
            ReadOnlyBgHex = "#22252E",
            ReadOnlyBorderHex = "#3F4352",
            ReadOnlyTextHex = "#F5F5F4",
            NavInactiveBgHex = "#1E2028",
            NavInactiveTextHex = "#D6D3D1",
            NavActiveBgHex = "#D97706",
            NavActivePressHex = "#92400E",
            BtnStartHex = "#10B981", BtnStartPressHex = "#047857",
            BtnStopHex = "#E11D48", BtnStopPressHex = "#9F1239",
            BtnResetHex = "#F59E0B", BtnResetPressHex = "#B45309",
            BtnTeachHex = "#B45309", BtnTeachPressHex = "#78350F",
            BtnMotionHex = "#2563EB", BtnMotionPressHex = "#1E40AF",
            BtnSecondaryHex = "#2E313D", BtnSecondaryPressHex = "#1A1C23",
            BtnPrimaryHex = "#D97706", BtnPrimaryPressHex = "#92400E",
            LampOffHex = "#323644", LampOffTextHex = "#E7E5E4",
            LampAlertOffHex = "#22252E", LampAlertOffTextHex = "#D6D3D1",
            LampOnGreenHex = "#10B981", LampOnAmberHex = "#F59E0B", LampOnRedHex = "#F43F5E",
            ButtonNormalSvg = @"Resource\Pic\Button\Flat\button_18_a.svg",
            ButtonPressedSvg = @"Resource\Pic\Button\Flat\button_18_b.svg",
            PillNormalSvg = @"Resource\Pic\Button\Flat\button_34_a.svg",
            PillPressedSvg = @"Resource\Pic\Button\Flat\button_34_b.svg",
            DataBoxSvg = TouchWinProControlFactory.FlatDataBoxSvg,
            CircleLedNormalSvg = TouchWinProControlFactory.CircularLedNormalSvg,
            CircleLedPressedSvg = TouchWinProControlFactory.CircularLedPressedSvg,
            CardCornerRadius = 8,
            CardBorderWidth = 1,
            HeaderAccentHeight = 3
        };

        /// <summary>
        /// Procedurally renders a crisp, resolution-adaptive industrial backdrop PNG for W100 common layer
        /// (dark left navigation rail + architectural engineering grid + theme accent line & micro-details).
        /// </summary>
        public string GenerateThemeBackdropPng(int width, int height, string tempDir)
        {
            Directory.CreateDirectory(tempDir);
            string outPath = Path.Combine(tempDir, $"theme_bg_{Id}_{width}x{height}.png");
            int railW = width >= 900 ? 180 : 0;
            int hdrH = height >= 500 ? 86 : 64;

            using (var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var bgCol = ColorTranslator.FromHtml(CanvasBgHex);
                var railCol = ColorTranslator.FromHtml(SidebarBgHex);
                var hdrCol = ColorTranslator.FromHtml(HeaderBgHex);
                var accCol = ColorTranslator.FromHtml(AccentPrimaryHex);
                var glowCol = ColorTranslator.FromHtml(AccentGlowHex);

                // 1. Base workspace background
                using (var b = new SolidBrush(bgCol))
                    g.FillRectangle(b, 0, 0, width, height);

                // 2. Subtle architectural engineering grid / dot matrix in workspace
                int gx0 = railW;
                if (Id == "cyber-dark-cockpit")
                {
                    // Precision dark blueprint grid + glowing corner HUD brackets
                    using (var pMinor = new Pen(Color.FromArgb(24, 56, 189, 248), 1f))
                    using (var pMajor = new Pen(Color.FromArgb(44, 6, 182, 212), 1f))
                    {
                        for (int x = gx0; x < width; x += 24)
                            g.DrawLine(((x - gx0) % 96 == 0) ? pMajor : pMinor, x, hdrH, x, height);
                        for (int y = hdrH; y < height; y += 24)
                            g.DrawLine(((y - hdrH) % 96 == 0) ? pMajor : pMinor, gx0, y, width, y);
                    }
                    // Subtle top-right & bottom-right cyber HUD corner ticks
                    using (var pHud = new Pen(Color.FromArgb(140, glowCol), 2f))
                    {
                        g.DrawLine(pHud, width - 28, hdrH + 10, width - 8, hdrH + 10);
                        g.DrawLine(pHud, width - 8, hdrH + 10, width - 8, hdrH + 30);
                        g.DrawLine(pHud, width - 28, height - 8, width - 8, height - 8);
                        g.DrawLine(pHud, width - 8, height - 28, width - 8, height - 8);
                    }
                }
                else if (Id == "siemens-precision-steel")
                {
                    // Crisp CNC millimeter grid + machined bevel rail edge + subtle bottom safety bar
                    using (var pGrid = new Pen(Color.FromArgb(30, 15, 41, 66), 1f))
                    {
                        for (int x = gx0; x < width; x += 32) g.DrawLine(pGrid, x, hdrH, x, height);
                        for (int y = hdrH; y < height; y += 32) g.DrawLine(pGrid, gx0, y, width, y);
                    }
                    using (var bTrim = new SolidBrush(Color.FromArgb(220, accCol)))
                        g.FillRectangle(bTrim, gx0, height - 4, width - gx0, 4);
                }
                else if (Id == "apple-porcelain-light")
                {
                    // Ultra-clean Apple/Braun porcelain surface: whisper-soft mist tint, zero visual clutter
                    using (var bSoft = new LinearGradientBrush(new Rectangle(gx0, hdrH, Math.Max(1, width - gx0), Math.Max(1, height - hdrH)),
                        Color.FromArgb(250, 252, 255), Color.FromArgb(241, 245, 249), LinearGradientMode.Vertical))
                    {
                        g.FillRectangle(bSoft, gx0, hdrH, width - gx0, height - hdrH);
                    }
                }
                else if (Id == "obsidian-gold-luxury")
                {
                    // Warm obsidian precision grid + champagne gold corner ticks & flagship bottom trim
                    using (var pMinor = new Pen(Color.FromArgb(18, 212, 175, 55), 1f))
                    using (var pMajor = new Pen(Color.FromArgb(34, 245, 158, 11), 1f))
                    {
                        for (int x = gx0; x < width; x += 32)
                            g.DrawLine(((x - gx0) % 128 == 0) ? pMajor : pMinor, x, hdrH, x, height);
                        for (int y = hdrH; y < height; y += 32)
                            g.DrawLine(((y - hdrH) % 128 == 0) ? pMajor : pMinor, gx0, y, width, y);
                    }
                    using (var pGold = new Pen(Color.FromArgb(170, glowCol), 2f))
                    {
                        g.DrawLine(pGold, width - 30, hdrH + 10, width - 8, hdrH + 10);
                        g.DrawLine(pGold, width - 8, hdrH + 10, width - 8, hdrH + 32);
                        g.DrawLine(pGold, width - 30, height - 8, width - 8, height - 8);
                        g.DrawLine(pGold, width - 8, height - 30, width - 8, height - 8);
                    }
                    using (var bGoldBar = new SolidBrush(Color.FromArgb(200, accCol)))
                        g.FillRectangle(bGoldBar, gx0, height - 3, width - gx0, 3);
                }
                else
                {
                    // Nordic SCADA subtle dot matrix
                    using (var bDot = new SolidBrush(Color.FromArgb(55, 148, 163, 184)))
                    {
                        for (int x = gx0 + 16; x < width; x += 24)
                            for (int y = hdrH + 16; y < height; y += 24)
                                g.FillRectangle(bDot, x, y, 2, 2);
                    }
                }

                // 3. Left Navigation Rail
                if (railW > 0)
                {
                    using (var bRail = new SolidBrush(railCol))
                        g.FillRectangle(bRail, 0, 0, railW, height);
                    Color edgeClr = IsLightHeader ? Color.FromArgb(203, 213, 225) : Color.FromArgb(IsDarkCanvas ? 120 : 80, accCol);
                    using (var pEdge = new Pen(edgeClr, IsLightHeader ? 1f : 2f))
                        g.DrawLine(pEdge, railW - 1, hdrH, railW - 1, height);
                }

                // 4. Top Full-Bleed Header Bar + Crisp Theme Accent Strip
                using (var bHdr = new SolidBrush(hdrCol))
                    g.FillRectangle(bHdr, 0, 0, width, hdrH);
                if (IsLightHeader)
                {
                    using (var bSep = new SolidBrush(Color.FromArgb(226, 232, 240)))
                        g.FillRectangle(bSep, 0, hdrH - 2, width, 2);
                    if (railW > 0)
                    {
                        using (var bAcc = new SolidBrush(accCol))
                            g.FillRectangle(bAcc, 0, hdrH - 3, railW, 3);
                    }
                }
                else
                {
                    using (var bAcc = new SolidBrush(accCol))
                        g.FillRectangle(bAcc, 0, hdrH - HeaderAccentHeight, width, HeaderAccentHeight);
                    if (IsDarkCanvas)
                    {
                        using (var pGlow = new Pen(Color.FromArgb(145, glowCol), 1f))
                            g.DrawLine(pGlow, 0, hdrH, width, hdrH);
                    }
                }

                bmp.Save(outPath, ImageFormat.Png);
            }
            return outPath;
        }
    }

    /// <summary>
    /// Reusable, project-agnostic batch optimizer and zero-blank bilingual engine for TouchWin Pro (.xjp).
    /// Supports multi-style industrial themes (nordic-scada-teal, cyber-dark-cockpit, siemens-precision-steel),
    /// anti-shift out-of-bounds fixes, GDI+ font auto-fit, and native ZH/EN multi-language table binding.
    /// </summary>
    public static class TouchWinProBatchOptimizer
    {
        public sealed class BatchScreenReport
        {
            public int winId;
            public string winName;
            public int totalControls;
            public int styledControls;
            public int bilingualControls;
            public int boundsFixed;
            public int errorsBefore;
            public int warningsBefore;
            public int errorsAfter;
            public int warningsAfter;
        }

        // Reusable industrial PLC/HMI Chinese -> English glossary (compact, idiomatic, fits industrial button/label boxes)
        private static readonly Dictionary<string, string> BuiltInGlossary = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // Navigation & Common
            ["主页"] = "Home",
            ["首页"] = "Home",
            ["打孔"] = "Drilling",
            ["钻孔"] = "Drilling",
            ["攻牙"] = "Tapping",
            ["攻丝"] = "Tapping",
            ["设置"] = "Settings",
            ["参数设置"] = "Parameters",
            ["监控"] = "Monitor",
            ["返回"] = "Back",
            ["确定"] = "OK",
            ["取消"] = "Cancel",
            ["写入"] = "Write",
            ["清零"] = "Reset",
            ["复位"] = "Reset",
            ["启动"] = "Start",
            ["停止"] = "Stop",
            ["暂停"] = "Pause",
            ["急停"] = "E-Stop",
            ["报警"] = "Alarm",
            ["开关"] = "Switch",
            ["手动"] = "Manual",
            ["自动"] = "Auto",
            ["单次运行"] = "Single Run",
            ["单次运行/停止"] = "Single Run",
            ["连续启动"] = "Auto Run",
            ["启动条件"] = "Start Ready",

            // Units & Symbols (keep crisp as-is)
            ["MM"] = "mm",
            ["mm"] = "mm",
            ["RPM"] = "RPM",
            ["rpm"] = "RPM",
            ["S"] = "s",
            ["s"] = "s",
            ["个"] = "pcs",
            ["次"] = "cnt",
            ["="] = "=",

            // Production & General Settings
            ["实时产量"] = "Live Qty",
            ["总产量"] = "Total Qty",
            ["生产速度"] = "Cycle Rate",
            ["设置生产数量"] = "Target Qty",
            ["气缸报警时间"] = "Cyl Alm Time",
            ["分度数据"] = "Index Data",
            ["分度速度"] = "Index Speed",
            ["分度慢速"] = "Index Slow",
            ["分度快速"] = "Index Fast",
            ["分度一圈"] = "Index\n1 Rev",
            ["分度\n一圈"] = "Index\n1 Rev",
            ["分度正点"] = "Index\nJog+",
            ["分度\n正点"] = "Index\nJog+",
            ["分度反点"] = "Index\nJog-",
            ["分度\n反点"] = "Index\nJog-",

            // Drilling / Tapping Telemetry & Motion
            ["进给位置"] = "Feed Pos",
            ["空料个数"] = "Empty Cnt",
            ["空料忽略次数"] = "Empty Skip",
            ["进给最大值"] = "Feed Max",
            ["进给上限值"] = "Feed Limit",
            ["进给平均值"] = "Feed Avg",
            ["主轴最大值"] = "Spdl Max",
            ["主轴上限值"] = "Spdl Limit",
            ["转矩平均值"] = "Torque Avg",
            ["转矩上限值"] = "Torque Max",
            ["转矩下限值"] = "Torque Min",
            ["丝锥防断值"] = "Tap Guard",
            ["盲孔报警值"] = "Blind Alm",
            ["打孔空转速度"] = "Idle Speed",
            ["打孔主轴速度"] = "Spindle RPM",
            ["打孔进给正转速度"] = "Feed Fwd",
            ["打孔进给反转速度"] = "Feed Rev",
            ["打孔返回延时"] = "Ret Delay",
            ["手动打孔速度"] = "Man Drill",
            ["手动进给速度"] = "Man Feed",
            ["正转速度"] = "Fwd Speed",
            ["反转速度"] = "Rev Speed",
            ["牙距设置"] = "Pitch Set",
            ["正牙模式"] = "RH Thread",
            ["反牙模式"] = "LH Thread",
            ["打孔主轴启动"] = "Spindle\nStart",
            ["打孔主轴\n启动"] = "Spindle\nStart",
            ["打孔主轴启动中"] = "Spindle\nRunning",
            ["打孔主轴\n启动中"] = "Spindle\nRunning",
            ["夹紧"] = "Clamp",
            ["夹紧中"] = "Clamped",
            ["进给进"] = "Feed+",
            ["进给退"] = "Feed-",
            ["攻丝进"] = "Tap+",
            ["攻丝退"] = "Tap-",
            ["更换丝锥关"] = "Tap Chg OFF",
            ["更换丝锥开"] = "Tap Chg ON",
            ["取工件原点"] = "Set Origin",
            ["取空转位置"] = "Set Idle Pos",
            ["取牙深位置"] = "Set Depth",
            ["取转矩起点"] = "Set Trq Start",
            ["取转矩终点"] = "Set Trq End",
            ["抬起页面"] = "Peck Lift",
            ["抬起关"] = "Peck OFF",
            ["抬起开"] = "Peck ON",
            ["一键对刀页面"] = "Auto Tool Set",

            // Station Config Cards
            ["速度设定"] = "Speed Config",
            ["区间设定"] = "Zone Config",
            ["延时设定"] = "Delay Config",
            ["齿轮比"] = "Gear Ratio",
            ["电机"] = "Motor",
            ["主轴"] = "Spindle",
            ["给进回原速度"] = "Feed Home Spd",
            ["给进校准速度"] = "Feed Cal Spd",
            ["原位延时"] = "Home Delay",
            ["空转延时"] = "Idle Delay",
            ["牙深延时"] = "Depth Delay",
            ["到达延时"] = "Arrive Delay",
            ["平均值起点偏移量+"] = "Avg Start Off+",
            ["平均值终点偏移量-"] = "Avg End Off-",
            ["最大值起点偏移量+"] = "Max Start Off+",
            ["最大值终点偏移量-"] = "Max End Off-",
            ["主轴刚性写入值"] = "Spdl Rigidity",
            ["主轴刚性\n写入值"] = "Spdl\nRigidity",
            ["进给刚性写入值"] = "Feed Rigidity",
            ["进给刚性\n写入值"] = "Feed\nRigidity",
            ["主轴脉冲数"] = "Spdl Pulses",
            ["进给脉冲数"] = "Feed Pulses",
            ["检测点写入"] = "Save CheckPt",
            ["检测点写入中"] = "Saving...",

            // Tool Setting Page
            ["工件原点"] = "Work Origin",
            ["对刀速度"] = "Tool Speed",
            ["对刀启动"] = "Start Tool Set",
            ["对刀启动中"] = "Tool Setting...",
            ["对刀启动\n中"] = "Tool\nSetting",
            ["对刀主轴复位速度"] = "Tool Home Spd",
            ["对刀主轴\n复位速度"] = "Tool Home\nSpeed",
            ["对刀复位主轴关"] = "Tool Spdl OFF",
            ["对刀复位\n主轴关"] = "Tool Spdl\nOFF",
            ["对刀复位主轴开"] = "Tool Spdl ON",
            ["对刀复位\n主轴开"] = "Tool Spdl\nON",
            ["对刀实时扭矩"] = "Live Torque",
            ["对刀实时\n扭矩"] = "Live\nTorque",
            ["对刀扭矩检测延时"] = "Trq Det Delay",
            ["对刀扭矩\n检测延时"] = "Trq Det\nDelay",
            ["对刀扭矩到达延时"] = "Trq Arr Delay",
            ["对刀扭矩\n到达延时"] = "Trq Arr\nDelay",
            ["对刀扭矩限制"] = "Torque Limit",
            ["对刀扭矩\n限制"] = "Torque\nLimit",
            ["对刀时B-e距离"] = "B-e Distance",
            ["对刀时C-e距离"] = "C-e Distance",
            ["攻牙e-D深度"] = "Tap e-D Depth",

            // IO Monitor Labels
            ["X0-急停"] = "X0-E-Stop",
            ["X1-连续启动"] = "X1-Auto Start",
            ["X2-暂停"] = "X2-Pause",
            ["X6-分度盘原点"] = "X6-Index Org",
            ["X10-夹紧原点"] = "X10-Clamp Org",
            ["X12-进给原点"] = "X12-Feed Org",
            ["X16-手动反转"] = "X16-Man Rev",
            ["Y0-主轴脉冲"] = "Y0-Spdl Pulse",
            ["Y1-进给脉冲"] = "Y1-Feed Pulse",
            ["Y2-分度脉冲"] = "Y2-Idx Pulse",
            ["Y3-备用"] = "Y3-Spare",
            ["Y3-下料"] = "Y3-Unload",
            ["Y4-主轴方向"] = "Y4-Spdl Dir",
            ["Y5-进给方向"] = "Y5-Feed Dir",
            ["Y6-分度方向"] = "Y6-Idx Dir",
            ["Y7-报警灯"] = "Y7-Alarm Lamp",
            ["Y10-吹气"] = "Y10-Air Blow",
            ["Y11-出料"] = "Y11-Discharge",
            ["Y12-回收气缸"] = "Y12-Return Cyl",
            ["Y13-夹紧气缸"] = "Y13-Clamp Cyl",
            ["Y14-偏差清零"] = "Y14-Dev Clear",
            ["Y15-检测气缸"] = "Y15-Check Cyl",

            // Crane / Hoisting (吊装/起重行业通用词库) & Universal Industrial Terms
            ["吊装系统"] = "Hoisting System",
            ["吊装监控"] = "Hoist Monitor",
            ["起重机"] = "Crane",
            ["桥式起重机"] = "Overhead Crane",
            ["龙门吊"] = "Gantry Crane",
            ["行车"] = "Crane",
            ["主钩"] = "Main Hook",
            ["副钩"] = "Aux Hook",
            ["起升"] = "Hoist Up",
            ["起升机构"] = "Hoist Unit",
            ["起吊"] = "Hoist",
            ["上升"] = "Up",
            ["下降"] = "Down",
            ["大车"] = "Bridge",
            ["大车运行"] = "Bridge Travel",
            ["大车左行"] = "Bridge Left",
            ["大车右行"] = "Bridge Right",
            ["小车"] = "Trolley",
            ["小车运行"] = "Trolley Travel",
            ["小车前行"] = "Trolley Fwd",
            ["小车后行"] = "Trolley Rev",
            ["卷扬"] = "Winch",
            ["抱闸"] = "Brake",
            ["抱闸打开"] = "Brake Open",
            ["抱闸闭合"] = "Brake Closed",
            ["起重量"] = "Load Weight",
            ["当前起重量"] = "Current Load",
            ["额定载荷"] = "Rated Load",
            ["超载报警"] = "Overload Alarm",
            ["超载保护"] = "Overload Prot",
            ["超载"] = "Overload",
            ["空载"] = "No Load",
            ["满载"] = "Full Load",
            ["吊钩高度"] = "Hook Height",
            ["起升高度"] = "Lift Height",
            ["防摇控制"] = "Anti-Sway",
            ["防摇开"] = "Anti-Sway ON",
            ["防摇关"] = "Anti-Sway OFF",
            ["风速"] = "Wind Speed",
            ["当前风速"] = "Wind Speed",
            ["倾角"] = "Tilt Angle",
            ["力矩"] = "Moment",
            ["力矩限制"] = "Moment Limit",
            ["上限位"] = "Upper Limit",
            ["下限位"] = "Lower Limit",
            ["左限位"] = "Left Limit",
            ["右限位"] = "Right Limit",
            ["前限位"] = "Fwd Limit",
            ["后限位"] = "Rev Limit",
            ["安全限位"] = "Safety Limits",
            ["遥控模式"] = "Remote Mode",
            ["本地模式"] = "Local Mode",
            ["驾驶室模式"] = "Cabin Mode",
            ["钢丝绳"] = "Wire Rope",
            ["吊具"] = "Spreader",
            ["锁紧"] = "Lock",
            ["解锁"] = "Unlock",
            ["低速"] = "Low Spd",
            ["高速"] = "High Spd",
            ["点动"] = "Jog",
            ["联动"] = "Linked",
            ["回零"] = "Home",
            ["变频器"] = "Inverter",
            ["变频器频率"] = "VFD Freq",
            ["电机电流"] = "Motor Current",
            ["安全门"] = "Safety Door",
            ["紧急停止"] = "Emergency Stop",
            ["系统就绪"] = "System Ready",
            ["故障复位"] = "Fault Reset",
            ["报警记录"] = "Alarm Log",
            ["实时报警"] = "Active Alarms",
            ["历史报警"] = "Alarm History",
            ["参数设置"] = "Parameters",
            ["手动调试"] = "Manual Debug",
            ["自动运行"] = "Auto Run",
            ["IO监控"] = "IO Monitor",
            ["限位与报警"] = "Limits & Alarms",
            ["正常"] = "Normal",
            ["异常"] = "Fault",
            ["报警"] = "Alarm",
            ["无报警"] = "No Alarm",
            ["待机"] = "Standby",
            ["运行中"] = "Running",
            ["已停止"] = "Stopped",

            // Palletizer (码垛机) & Flying/Taper Shear (追剪/飞剪/锥形剪) Industrial Glossary
            ["码垛机"] = "Palletizer",
            ["码垛监控"] = "Palletizer Monitor",
            ["码垛参数"] = "Pallet Params",
            ["垛型配方"] = "Pattern Recipe",
            ["垛型选择"] = "Pattern Select",
            ["垛型编号"] = "Pattern No.",
            ["当前层数"] = "Current Layer",
            ["设定层数"] = "Target Layers",
            ["当前箱数"] = "Current Box",
            ["每层行数"] = "Rows / Layer",
            ["每层列数"] = "Cols / Layer",
            ["箱体长度"] = "Box Length",
            ["箱体宽度"] = "Box Width",
            ["箱体高度"] = "Box Height",
            ["奇数层交错"] = "Odd Layer Offset",
            ["偶数层交错"] = "Even Layer Offset",
            ["真空吸盘"] = "Vacuum Cup",
            ["吸盘吸合"] = "Vacuum ON",
            ["吸盘释放"] = "Vacuum OFF",
            ["夹爪夹紧"] = "Gripper Close",
            ["夹爪松开"] = "Gripper Open",
            ["来料到位"] = "Infeed Ready",
            ["托盘到位"] = "Pallet Ready",
            ["满垛完成"] = "Pallet Full",
            ["换托盘"] = "Change Pallet",
            ["抓取点示教"] = "Teach Pick Pos",
            ["放料点示教"] = "Teach Place Pos",
            ["安全高度"] = "Safe Height",
            ["码垛节拍"] = "Cycle Rate",
            ["X轴位置"] = "X-Axis Pos",
            ["Y轴位置"] = "Y-Axis Pos",
            ["Z轴位置"] = "Z-Axis Pos",
            ["R轴角度"] = "R-Axis Angle",
            ["四轴回原"] = "Home All Axes",
            ["追剪"] = "Flying Shear",
            ["飞剪"] = "Rotary Shear",
            ["锥形剪"] = "Taper Shear",
            ["定长切断"] = "Cut-to-Length",
            ["定长设定"] = "Target Length",
            ["切断长度"] = "Cut Length",
            ["当前计米"] = "Live Meter",
            ["计米清零"] = "Reset Meter",
            ["送料速度"] = "Feed Speed",
            ["主轴线速度"] = "Line Speed",
            ["同步区长度"] = "Sync Zone Len",
            ["电子凸轮"] = "E-Cam",
            ["凸轮耦合"] = "Cam Engage",
            ["凸轮脱开"] = "Cam Disengage",
            ["刀相位补偿"] = "Knife Phase Comp",
            ["切刀位置"] = "Knife Pos",
            ["切刀回零"] = "Knife Home",
            ["单次剪切"] = "Single Cut",
            ["连续追剪"] = "Auto Shear",
            ["压料轮压紧"] = "Pinch Roll Close",
            ["压料轮松开"] = "Pinch Roll Open",
            ["总切断数"] = "Total Cuts",
            ["设定切数"] = "Target Cuts",
            ["伺服使能"] = "Servo Enable",
            ["伺服就绪"] = "Servo Ready",
            ["手动调试页"] = "Manual Jog",
            ["配方与参数"] = "Recipe & Params"
        };

        public static string TranslateText(string zh, Dictionary<string, string> customMap, string existingEn)
        {
            if (string.IsNullOrWhiteSpace(zh)) return "";
            string trimmed = zh.Trim();

            if (customMap != null)
            {
                if (customMap.TryGetValue(zh, out string c1) && !string.IsNullOrWhiteSpace(c1)) return c1;
                if (customMap.TryGetValue(trimmed, out string c2) && !string.IsNullOrWhiteSpace(c2)) return c2;
            }

            if (BuiltInGlossary.TryGetValue(zh, out string b1)) return b1;
            if (BuiltInGlossary.TryGetValue(trimmed, out string b2)) return b2;
            string flat = trimmed.Replace("\r", "").Replace("\n", "");
            if (BuiltInGlossary.TryGetValue(flat, out string b3)) return b3;

            // Dynamic industrial patterns
            Match m;
            if ((m = Regex.Match(flat, @"^工位(\d+)打孔设置$")).Success) return $"Stn {m.Groups[1].Value} Drill Cfg";
            if ((m = Regex.Match(flat, @"^工位(\d+)攻牙设置$")).Success) return $"Stn {m.Groups[1].Value} Tap Cfg";
            if ((m = Regex.Match(flat, @"^工位(\d+)打孔$")).Success) return $"Stn {m.Groups[1].Value} Drill";
            if ((m = Regex.Match(flat, @"^工(\d+)位打孔$")).Success) return $"Stn {m.Groups[1].Value} Drill";
            if ((m = Regex.Match(flat, @"^工位(\d+)攻牙$")).Success) return $"Stn {m.Groups[1].Value} Tap";
            if ((m = Regex.Match(flat, @"^攻牙(\d+)攻牙$")).Success) return $"Stn {m.Groups[1].Value} Tap";
            if ((m = Regex.Match(flat, @"^抬起位置(\d+)$")).Success) return $"Peck Pos {m.Groups[1].Value}";
            if ((m = Regex.Match(flat, @"^抬起高度(\d+)$")).Success) return $"Peck Ht {m.Groups[1].Value}";
            if ((m = Regex.Match(flat, @"^(X\d+)-进给报警$")).Success) return $"{m.Groups[1].Value}-Feed Alm";
            if ((m = Regex.Match(flat, @"^(X\d+)-钻孔(\d+)原点信号$")).Success) return $"{m.Groups[1].Value}-Drill{m.Groups[2].Value} Org";
            if ((m = Regex.Match(flat, @"^(X\d+)-攻牙(\d+)原点信号$")).Success) return $"{m.Groups[1].Value}-Tap{m.Groups[2].Value} Org";

            // Pure ASCII / numbers / IO codes (e.g. X0, Y12, M900, HD100) keep verbatim
            if (Regex.IsMatch(flat, @"^[\x20-\x7E]+$")) return trimmed;

            // Preserve existing non-empty English translation from StrLabelDT/StrStatusDT if available
            if (!string.IsNullOrWhiteSpace(existingEn)) return existingEn.Trim();

            // Zero-blank fallback: never return empty string for non-empty source text
            return zh;
        }

        public static bool IsDarkColor(Color c)
        {
            double lum = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
            return lum < 95.0;
        }

        public static Color ParseWinColor(JToken tok, Color fallback)
        {
            if (tok == null) return fallback;
            if (tok.Type == JTokenType.Integer)
            {
                int v = tok.Value<int>();
                return Color.FromArgb(v & 0xFF, (v >> 8) & 0xFF, (v >> 16) & 0xFF);
            }
            string s = tok.ToString().Trim();
            var parts = s.Split(',');
            if (parts.Length >= 3 &&
                int.TryParse(parts[0].Trim(), out int r) &&
                int.TryParse(parts[1].Trim(), out int g) &&
                int.TryParse(parts[2].Trim(), out int b))
            {
                return Color.FromArgb(ClampByte(r), ClampByte(g), ClampByte(b));
            }
            return fallback;
        }

        private static int ClampByte(int v) => v < 0 ? 0 : (v > 255 ? 255 : v);

        /// <summary>
        /// Chooses a cohesive theme-aware button color pair (normal, pressed) based on text semantics & theme profile.
        /// </summary>
        public static (int offWin32, int onWin32, int txtWin32) ChooseButtonPalette(
            string shortType, string text, int sx, int w, int h, int winId, bool hasJump, HmiThemeProfile theme = null)
        {
            var tp = theme ?? HmiThemeProfile.NordicScadaTeal();
            int cNavOff = TouchWinProControlFactory.ParseColorToWin32(tp.NavInactiveBgHex, 4274221);
            int cNavTxt = TouchWinProControlFactory.ParseColorToWin32(tp.NavInactiveTextHex, 15788258);
            int cNavAct = TouchWinProControlFactory.ParseColorToWin32(tp.NavActiveBgHex, 7239183);
            int cPrimary = TouchWinProControlFactory.ParseColorToWin32(tp.BtnPrimaryHex, 15426341);
            int cPrimaryPress = TouchWinProControlFactory.ParseColorToWin32(tp.BtnPrimaryPressHex, 9058846);
            int cStart = TouchWinProControlFactory.ParseColorToWin32(tp.BtnStartHex, 6919685);
            int cStartPress = TouchWinProControlFactory.ParseColorToWin32(tp.BtnStartPressHex, 4611846);
            int cTeach = TouchWinProControlFactory.ParseColorToWin32(tp.BtnTeachHex, 8950797);
            int cTeachPress = TouchWinProControlFactory.ParseColorToWin32(tp.BtnTeachPressHex, 5856785);
            int cReset = TouchWinProControlFactory.ParseColorToWin32(tp.BtnResetHex, 423897);
            int cResetPress = TouchWinProControlFactory.ParseColorToWin32(tp.BtnResetPressHex, 934034);
            int cStop = TouchWinProControlFactory.ParseColorToWin32(tp.BtnStopHex, 2500316);
            int cStopPress = TouchWinProControlFactory.ParseColorToWin32(tp.BtnStopPressHex, 1908095);
            int cMotion = TouchWinProControlFactory.ParseColorToWin32(tp.BtnMotionHex, 13075458);
            int cMotionPress = TouchWinProControlFactory.ParseColorToWin32(tp.BtnMotionPressHex, 8739079);
            int cSecondary = TouchWinProControlFactory.ParseColorToWin32(tp.BtnSecondaryHex, 6903111);
            int cSecondaryPress = TouchWinProControlFactory.ParseColorToWin32(tp.BtnSecondaryPressHex, 3877150);
            int cWhite = 16777215;

            string t = (text ?? "").Replace("\r", "").Replace("\n", "").Replace(" ", "").Trim();

            // Common left rail navigation buttons (Win 100)
            if (winId == 100 && sx < 180)
                return (cNavOff, cNavAct, cNavTxt);

            // Language switcher pills
            if (t == "中文" || t == "ZH") return (cNavAct, cPrimaryPress, cWhite);
            if (t.Equals("EN", StringComparison.OrdinalIgnoreCase)) return (cNavOff, cNavAct, cNavTxt);

            // Back / Return
            if (t.Contains("返回") || t.Equals("Back", StringComparison.OrdinalIgnoreCase))
                return (cSecondary, cSecondaryPress, cWhite);

            // Screen jump / station selector tabs
            if (shortType == "FunctionKeyControl" || hasJump)
            {
                if (t.Contains("抬起") || t.Contains("参数") || t.Contains("对刀"))
                    return (cSecondary, cNavAct, cWhite);
                return (cPrimary, cPrimaryPress, cWhite);
            }

            // Semantic actions for KeypadControl
            if (t.Contains("急停") || t.Contains("停止") || t.Contains("报警"))
                return (cStop, cStopPress, cWhite);
            if (t.Contains("清零") || t.Contains("复位") || t.Contains("反点") || t.Contains("反转"))
                return (cReset, cResetPress, cWhite);
            if (t.Contains("启动") || t.Contains("运行") || t.Contains("单次") || t.Contains("写入"))
                return (cStart, cStartPress, cWhite);
            if (t.Contains("取"))
                return (cTeach, cTeachPress, cWhite);
            if (t.Contains("进给") || t.Contains("攻丝") || t.Contains("分度") || t.Contains("夹紧"))
                return (cMotion, cMotionPress, cWhite);

            return (cPrimary, cPrimaryPress, cWhite);
        }

        public static (int offWin32, int onWin32, int offTxtWin32, int onTxtWin32) ChooseLampPalette(string text, HmiThemeProfile theme = null)
        {
            var tp = theme ?? HmiThemeProfile.NordicScadaTeal();
            int cOff = TouchWinProControlFactory.ParseColorToWin32(tp.LampOffHex, 9139300);
            int cOffTxt = TouchWinProControlFactory.ParseColorToWin32(tp.LampOffTextHex, 16777215);
            int cAlertOff = TouchWinProControlFactory.ParseColorToWin32(tp.LampAlertOffHex, 14800331);
            int cAlertOffTxt = TouchWinProControlFactory.ParseColorToWin32(tp.LampAlertOffTextHex, 5587251);
            int cOnGreen = TouchWinProControlFactory.ParseColorToWin32(tp.LampOnGreenHex, 8499472);
            int cOnRed = TouchWinProControlFactory.ParseColorToWin32(tp.LampOnRedHex, 4474095);
            int cOnAmber = TouchWinProControlFactory.ParseColorToWin32(tp.LampOnAmberHex, 761589);
            int cWhite = 16777215;

            string t = (text ?? "").Replace("\r", "").Replace("\n", "");
            if (t.Contains("报警") || t.Contains("急停") || t.Contains("故障"))
                return (cAlertOff, cOnRed, cAlertOffTxt, cWhite);
            if (t.Contains("更换") || t.Contains("反牙"))
                return (cOff, cOnAmber, cOffTxt, cWhite);
            return (cOff, cOnGreen, cOffTxt, cWhite);
        }

        /// <summary>
        /// Semantic industrial typography role classifier for StaticStringControl so font sizes stay cohesive
        /// across every screen instead of inheriting erratic legacy sizes (9pt..26pt).
        /// </summary>
        private static readonly HashSet<string> SectionHeaderKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "速度设定", "区间设定", "延时设定", "齿轮比", "开关", "分度数据",
            "实时生产监控", "基础生产设置", "分度盘驱动参数", "工位参数快捷直达",
            "设备信息与运维入口", "抬起功能控制"
        };

        public static (double zhTargetPt, double zhMinPt, double enTargetPt, double enMinPt) GetSemanticTextScale(
            string zhText, int sx, int sy, int w, int h, bool onDarkSurface, bool isUnit, double densityBoostPt = 0.0)
        {
            string flat = (zhText ?? "").Replace("\r", "").Replace("\n", "").Trim();

            // 1. Unit suffixes (mm, m/min, m/s, RPM, s, t, °, %) — never inflate above 10pt so narrow unit boxes never wrap
            if (isUnit || Regex.IsMatch(flat, @"^(mm|cm|m|m/s|m/min|mm/s|kg|t|s|ms|Hz|RPM|MPa|kPa|bar|V|A|kW|°|%|℃|个|次)$", RegexOptions.IgnoreCase))
                return (10.0, 7.5, 9.5, 7.5);

            // 2. Explanation / parameter note strips (e.g. "说明：...", "Note:...") or long compact subtitles
            if (flat.StartsWith("说明") || flat.StartsWith("注") || flat.StartsWith("Note", StringComparison.OrdinalIgnoreCase) || (flat.Length >= 15 && h <= 26))
                return (9.5, 7.5, 9.0, 7.5);

            // 3. Top dark header bar title / slogan or left dark-rail page title
            if (onDarkSurface && sy < 110)
                return (h <= 24 ? 10.5 : 13.5 + densityBoostPt * 0.5, h <= 24 ? 8.0 : 10.0, h <= 24 ? 9.5 : 11.5 + densityBoostPt * 0.5, 8.0);

            // 4. Card section headers (slightly larger than body labels for crisp visual hierarchy)
            if (SectionHeaderKeywords.Contains(flat))
                return (13.5 + densityBoostPt * 0.5, 10.5, 11.5 + densityBoostPt * 0.5, 9.0);

            // 5. Dense IO Monitor table rows (X0-急停, X15-攻牙11原点信号, Y0-主轴脉冲, ...)
            if (Regex.IsMatch(flat, @"^[XYM]\d+-"))
                return (10.5, 8.5, 9.5, 8.0);

            // 6. Standard body parameter labels (density-adaptive, allowing down to 8.0pt on compact 800x480 screens)
            return (12.0 + densityBoostPt, h <= 30 ? 8.5 : 9.5, 10.5 + densityBoostPt * 0.85, 8.0);
        }

        /// <summary>
        /// Computes a clean font size that fits text within (maxW, maxH) using real Windows GDI+ metrics
        /// matching default DrawString rendering (no typographic under-estimation!).
        /// </summary>
        public static double FitFontPt(string text, string fontName, double targetPt, int boxW, int boxH, double minPt = 7.5, double maxPt = 28.0, int padWOverride = -1)
        {
            double start = Math.Min(maxPt, Math.Max(minPt, targetPt));
            if (string.IsNullOrWhiteSpace(text)) return start;
            int padW = padWOverride >= 0 ? padWOverride : (boxW <= 44 ? 2 : 6);
            int padH = boxH <= 28 ? 2 : 4;
            int maxW = Math.Max(14, boxW - padW);
            int maxH = Math.Max(12, boxH - padH);

            var lines = text.Replace("\r\n", "\n").Split('\n');
            using (var bmp = new Bitmap(16, 16))
            using (var g = Graphics.FromImage(bmp))
            {
                for (double pt = start; pt >= minPt; pt -= 0.5)
                {
                    using (var f = new Font(fontName, (float)pt, FontStyle.Regular, GraphicsUnit.Point))
                    {
                        float mw = 0f, th = 0f;
                        foreach (var ln in lines)
                        {
                            var sz = g.MeasureString(ln.Length == 0 ? " " : ln, f);
                            if (sz.Width > mw) mw = sz.Width;
                            th += sz.Height;
                        }
                        if (mw <= maxW && th <= maxH) return pt;
                    }
                }
            }
            return minPt;
        }
    }
}
