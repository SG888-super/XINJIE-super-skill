using System.Collections.Generic;

namespace XinjeTouchWinPro.McpServer
{
    public static class McpToolCatalog
    {
        public static List<Dictionary<string, object>> GetTools()
        {
            return new List<Dictionary<string, object>>
            {
                Tool("twp_doctor", "Check local TouchWin Pro installation (TS series .xjp), hmi.db register database, and official screen resolution templates.",
                    new Dictionary<string, object>()),

                Tool("twp_inspect_project", "Read-only inspect of a TouchWin Pro (.xjp) project: source SHA-256, HMI model/resolution, PLC devices, all user screens, native control breakdown, layout issue counts, and bound PLC registers.",
                    new Dictionary<string, object>
                    {
                        ["projectPath"] = Str("Path to the .xjp project file.")
                    }, "projectPath"),

                Tool("twp_inspect_screen", "Deep-inspect a specific TS5 user screen (winId): returns every real native control with screen-relative (sx, sy, w, h), text, typography, colors, PLC bindings, jump target, and layout/text-clipping issues.",
                    new Dictionary<string, object>
                    {
                        ["projectPath"] = Str("Path to the .xjp project file."),
                        ["winId"] = Int("User screen window ID (e.g. 1, 10, 100).")
                    }, "projectPath", "winId"),

                Tool("twp_audit_layout", "Audit 1 or all user screens in a .xjp project for out-of-bounds controls, Windows font-metric text clipping, and control overlaps.",
                    new Dictionary<string, object>
                    {
                        ["projectPath"] = Str("Path to the .xjp project file."),
                        ["winId"] = Int("Optional single screen ID to audit."),
                        ["winIds"] = ArrInt("Optional list of screen IDs to audit. Omit to audit all user screens.")
                    }, "projectPath"),

                Tool("twp_render_preview", "Render a 1:1 offline PNG preview of a TS5 screen (supports previewLang: 0=Chinese, 1=English, compositing common layers, and drawing diagnostic overlays for clipped/out-of-bounds controls).",
                    new Dictionary<string, object>
                    {
                        ["projectPath"] = Str("Path to the .xjp project file."),
                        ["winId"] = Int("User screen window ID."),
                        ["outputPngPath"] = Str("Destination .png file path."),
                        ["previewLang"] = Int("Language slot to preview: 0=Chinese (default), 1=English."),
                        ["compositeCommonLayer"] = Bool("Composite referenced common/bottom layer screens like Win 100 (default true)."),
                        ["showDiagnosticOverlay"] = Bool("Draw dashed red/amber diagnostic boxes on clipped or out-of-bounds controls (default true).")
                    }, "projectPath", "winId", "outputPngPath"),

                Tool("twp_edit_controls", "Guarded, lossless editor for existing native TS5 controls on a screen. Supports expectedSourceSha256 guard, dry-run diff, native ZH/EN multi-language binding (StrLabelDT/StrStatusDT/MutiStyles), flat vector SVG skin tinting, strict vendor DLL schema validation, and round-trip re-open verification.",
                    new Dictionary<string, object>
                    {
                        ["projectPath"] = Str("Path to source .xjp project file."),
                        ["winId"] = Int("Target screen window ID."),
                        ["expectedSourceSha256"] = Str("Optional SHA-256 pre-image guard from twp_inspect_project/screen."),
                        ["screenBgColor"] = Str("Optional new screen background color (#RRGGBB or 'R, G, B')."),
                        ["edits"] = ObjArr("Array of edit items: { ctrlName, index?, expectedType?, sx?, sy?, w?, h?, text?, textEn?, onText?, onTextEn?, fontName?, fontSize?, fontSizeEn?, align?('center'|'left'|'right'), textColor?, fillColor?, useFill?, onFillColor?, borderColor?, borderWidth?, cornerRadius?, useFlatSkin?, pillStyle?, plcReadAddr?, plcWriteAddr?, plcStatusAddr? }."),
                        ["commit"] = Bool("False (default) for dry-run preview; true to write .xjp."),
                        ["outputPath"] = Str("New output .xjp path when commit=true."),
                        ["backupPath"] = Str("Mandatory backup path if modifying projectPath in-place.")
                    }, "projectPath", "winId", "edits"),

                Tool("twp_add_controls", "Add 100% real native TS5 controls (static_text, card_rect, numeric_display, numeric_input, bit_button, pilot_lamp, screen_jump, language_switch) with native flat vector SVG skins, ZH/EN multi-language bindings (StrLabelDT/StrStatusDT/MutiStyles), PLC bindings via hmi.db, and strict vendor DLL schema validation.",
                    new Dictionary<string, object>
                    {
                        ["projectPath"] = Str("Path to source .xjp project file."),
                        ["winId"] = Int("Target screen window ID."),
                        ["controls"] = ObjArr("Array of native control specs: { type, sx, sy, w, h, text?, textEn?, onText?, onTextEn?, targetLang?(0=ZH,1=EN), addr?, plcReadAddr?, plcWriteAddr?, plcStatusAddr?, bits?, decimals?, targetWinNo?, fontName?, fontSize?, fontSizeEn?, align?('center'|'left'|'right'), textColor?, fillColor?, onFillColor?, borderColor?, cornerRadius?, pillStyle?, sendToBack? }."),
                        ["commit"] = Bool("False (default) for dry-run; true to write .xjp."),
                        ["outputPath"] = Str("New output .xjp path when commit=true."),
                        ["backupPath"] = Str("Mandatory backup path if modifying projectPath in-place.")
                    }, "projectPath", "winId", "controls"),

                Tool("twp_clone_screen", "Clone an existing TS5 screen into a new window ID with optional text replacements (e.g. cloning a station page for another station).",
                    new Dictionary<string, object>
                    {
                        ["projectPath"] = Str("Path to source .xjp project file."),
                        ["sourceWinId"] = Int("Existing screen ID to clone."),
                        ["newWinId"] = Int("New unused screen ID."),
                        ["newWinName"] = Str("Display name for the cloned screen."),
                        ["textReplacements"] = new Dictionary<string, object> { ["type"] = "object", ["description"] = "Optional map of oldText -> newText replacements across controls." },
                        ["commit"] = Bool("False (default) for dry-run; true to write .xjp."),
                        ["outputPath"] = Str("New output .xjp path when commit=true."),
                        ["backupPath"] = Str("Mandatory backup path if modifying in-place.")
                    }, "projectPath", "sourceWinId", "newWinId"),

                Tool("twp_create_project", "Create a brand-new TouchWin Pro (.xjp) project from an official resolution template (e.g. 1024x600, 800x480).",
                    new Dictionary<string, object>
                    {
                        ["outputPath"] = Str("Destination .xjp file path."),
                        ["resolution"] = Str("Resolution folder name, e.g. '1024x600' or '800x480' (default '1024x600')."),
                        ["hmiModel"] = Str("Optional HMI model label, e.g. 'TS5-1000-E/W/4G'.")
                    }, "outputPath"),

                Tool("twp_cross_check_plc", "Cross-check all TS5 HMI PLC register bindings against an xdp_inspect_project JSON export to verify PLC<->HMI register contract coverage.",
                    new Dictionary<string, object>
                    {
                        ["projectPath"] = Str("Path to .xjp project file."),
                        ["xdpInspectJsonPath"] = Str("Path to JSON output from xdp_inspect_project.")
                    }, "projectPath", "xdpInspectJsonPath"),

                Tool("twp_audit_texts", "Read-only audit of all user screens' text controls, StrLabelDT/StrStatusDT multi-language bindings, manual-only text controls, ManualTxts-vs-table mismatches, and English blank-risk counts.",
                    new Dictionary<string, object>
                    {
                        ["projectPath"] = Str("Path to .xjp project file.")
                    }, "projectPath"),

                Tool("twp_batch_optimize", "Reusable project-wide or screen-scoped optimizer + zero-blank bilingual engine for TS5 (.xjp). Applies pure-flat modern industrial styling ('industrial-light-flat' or 'none'), anti-shift out-of-bounds fixes, GDI+ font auto-fit, native ZH/EN StrLabelDT/StrStatusDT binding (preserving $type/$values and Langs[2..15]), optional PFW260 language switchers, and strict vendor DLL validation on every screen and Context.",
                    new Dictionary<string, object>
                    {
                        ["projectPath"] = Str("Path to source .xjp project file."),
                        ["winIds"] = ArrInt("Optional screen IDs to process; omit to process ALL user screens."),
                        ["theme"] = Str("Theme preset: 'nordic-scada-teal' (A), 'cyber-dark-cockpit' (B), 'siemens-precision-steel' (C), 'apple-porcelain-light' (D), 'obsidian-gold-luxury' (E), or 'none'."),
                        ["generateThemeBackdrop"] = Bool("Procedurally generate & embed a crisp theme-matched W100 common backdrop PNG when workspaceBgImagePath is omitted (default true)."),
                        ["addTopStatusBar"] = Bool("Opt-in: add a native PLC-bound top running status lamp trio (RUN/PAUSE/ALARM) to Home W1 header (default false)."),
                        ["topStatusRunAddr"] = Str("Optional PLC bit address for top RUN lamp when addTopStatusBar=true (default 'M0')."),
                        ["topStatusPauseAddr"] = Str("Optional PLC bit address for top PAUSE lamp when addTopStatusBar=true (default 'M1')."),
                        ["topStatusAlarmAddr"] = Str("Optional PLC bit address for top ALARM lamp when addTopStatusBar=true (default 'M2')."),
                        ["applyBilingual"] = Bool("Bind all text controls natively to ZH/EN tables with zero-blank fallback guard (default true)."),
                        ["translations"] = new Dictionary<string, object> { ["type"] = "object", ["description"] = "Optional map of Chinese -> English overrides merged on top of built-in industrial glossary." },
                        ["fixOutOfBounds"] = Bool("Trim overflowing right/bottom widths without shifting sx/sy leftward (default true)."),
                        ["autoFitFonts"] = Bool("Shrink overly large fonts cleanly via Windows GDI+ metrics to prevent clipping (default true)."),
                        ["clearExtraLanguages"] = Bool("Clear unused language slots 2..15 so legacy long strings never trigger TouchWin Pro CacuMinSize control stretching on language switch (default true)."),
                        ["workspaceBgImagePath"] = Str("Optional 1024x600 PNG/JPG/SVG wallpaper to apply natively to common layer Win 100 across all screens."),
                        ["homeBgImagePath"] = Str("Optional right-workspace PNG/JPG/SVG hero wallpaper to insert natively behind Home Win 1 controls."),
                        ["homeMachineGifPath"] = Str("Optional animated GIF or 3D PNG centerpiece to replace Home Win 1 main equipment graphic G0."),
                        ["highlightSidebarActive"] = Bool("Overlay an active left-sidebar highlight button + vertical accent bar on the active section screen (default false)."),
                        ["addLangSwitchOnWinId"] = Int("Optional screen ID (e.g. 1) to inject native ZH/EN PFW260 switcher pills if absent."),
                        ["commit"] = Bool("False (default) for dry-run; true to write .xjp."),
                        ["outputPath"] = Str("Destination .xjp path when commit=true."),
                        ["backupPath"] = Str("Backup path if modifying in-place.")
                    }, "projectPath"),

                Tool("twp_session_open", "Open a .xjp project ONCE into a fast persistent unpacked workspace session for real-time interactive editing (returns sessionId, hmi, screens with bottomWinId/topWinId, and text audit).",
                    new Dictionary<string, object>
                    {
                        ["projectPath"] = Str("Path to source .xjp project file.")
                    }, "projectPath"),

                Tool("twp_session_get_screen", "Read a screen directly from the active session workspace (~5ms) including ALL main controls plus bottom/top common-layer controls (Tempelement.BottomWinId/TopWinId), bilingual ZH/EN texts, and resolved embedded image paths.",
                    new Dictionary<string, object>
                    {
                        ["sessionId"] = Str("Session ID returned by twp_session_open."),
                        ["winId"] = Int("Screen window ID."),
                        ["includeLayers"] = Bool("Include bottom/top shared layer controls (default true).")
                    }, "sessionId", "winId"),

                Tool("twp_session_apply_edits", "Apply lossless control edits directly to the active unpacked session workspace with full native TouchWin Pro DLL schema validation (~30ms, zero full-archive repack).",
                    new Dictionary<string, object>
                    {
                        ["sessionId"] = Str("Session ID returned by twp_session_open."),
                        ["winId"] = Int("Screen window ID."),
                        ["screenBgColor"] = Str("Optional new screen background color."),
                        ["edits"] = ObjArr("Array of control edits (same schema as twp_edit_controls).")
                    }, "sessionId", "winId", "edits"),

                Tool("twp_session_add_controls", "Add 100% native TS5 controls directly into the active session screen with vendor DLL schema validation.",
                    new Dictionary<string, object>
                    {
                        ["sessionId"] = Str("Session ID returned by twp_session_open."),
                        ["winId"] = Int("Target screen window ID."),
                        ["controls"] = ObjArr("Array of native control specs (same schema as twp_add_controls).")
                    }, "sessionId", "winId", "controls"),

                Tool("twp_session_delete_controls", "Delete specified controls by ctrlName from the active session screen with vendor DLL schema validation.",
                    new Dictionary<string, object>
                    {
                        ["sessionId"] = Str("Session ID returned by twp_session_open."),
                        ["winId"] = Int("Target screen window ID."),
                        ["ctrlNames"] = new Dictionary<string, object> { ["type"] = "array", ["items"] = new Dictionary<string, object> { ["type"] = "string" }, ["description"] = "Control names to delete." }
                    }, "sessionId", "winId", "ctrlNames"),

                Tool("twp_session_add_screen", "Create a new blank screen or clone an existing screen inside the active live Studio session with official HMIWindow_V2 validation.",
                    new Dictionary<string, object>
                    {
                        ["sessionId"] = Str("Session ID returned by twp_session_open."),
                        ["winName"] = Str("Display title for the new screen (e.g. '起升参数设置')."),
                        ["sourceWinId"] = Int("Optional base screen ID to inherit resolution/layers from."),
                        ["cloneControls"] = Bool("False (default) for blank screen; true to clone controls from sourceWinId."),
                        ["newWinId"] = Int("Optional explicit new screen ID; auto-allocates next free ID if omitted.")
                    }, "sessionId"),

                Tool("twp_session_save", "Pack the active session workspace into a valid TouchWin Pro .xjp file via native FileModuleHelper.Save.",
                    new Dictionary<string, object>
                    {
                        ["sessionId"] = Str("Session ID returned by twp_session_open."),
                        ["outputPath"] = Str("Destination .xjp path.")
                    }, "sessionId", "outputPath"),

                Tool("twp_session_close", "Close and clean up the active unpacked session workspace.",
                    new Dictionary<string, object>
                    {
                        ["sessionId"] = Str("Optional session ID.")
                    }),

                Tool("twp_session_undo", "Undo the most recent mutating operation in the active editing session (geometry/text/style edits, multi-select align/fit, add/delete controls, add screen, register replace, alarm import).",
                    new Dictionary<string, object>
                    {
                        ["sessionId"] = Str("Session ID returned by twp_session_open.")
                    }, "sessionId"),

                Tool("twp_session_redo", "Redo the most recently undone operation in the active editing session.",
                    new Dictionary<string, object>
                    {
                        ["sessionId"] = Str("Session ID returned by twp_session_open.")
                    }, "sessionId"),

                Tool("twp_list_alarms", "Read all native AlarmLogin entries (PagesGroup\\Pages -> AlarmConfigProperty.ConfigInfoLst) with resolved ZH/EN multi-language messages.",
                    new Dictionary<string, object>
                    {
                        ["projectPath"] = Str("Path to source .xjp project file.")
                    }, "projectPath"),

                Tool("twp_import_alarms", "Batch import alarms from CSV file, CSV text, or structured JSON array into native TouchWin Pro AlarmConfigProperty + StrLabelDT bilingual multi-language table, validated against official Hmi.Project.ProjectAlarmLogin.",
                    new Dictionary<string, object>
                    {
                        ["projectPath"] = Str("Path to source .xjp project file."),
                        ["csvPath"] = Str("Optional UTF-8/GBK CSV file path with columns: groupNo,groupName,grade,addr,triggerMode,conditionValue,textZh,textEn,beeper,lightScreen,popWinNo."),
                        ["csvText"] = Str("Optional raw CSV text (alternative to csvPath)."),
                        ["alarms"] = ObjArr("Optional structured array of alarm objects (alternative to csvPath/csvText)."),
                        ["mode"] = Str("'replace' (default) to replace existing alarm list, or 'append' to append."),
                        ["commit"] = Bool("False (default) for dry-run; true to write .xjp."),
                        ["outputPath"] = Str("Destination .xjp path when commit=true."),
                        ["backupPath"] = Str("Backup path if modifying in-place.")
                    }, "projectPath"),

                Tool("twp_session_list_alarms", "Read all native AlarmLogin entries from the active live Studio session.",
                    new Dictionary<string, object>
                    {
                        ["sessionId"] = Str("Session ID returned by twp_session_open.")
                    }, "sessionId"),

                Tool("twp_session_import_alarms", "Batch import alarms (CSV file, CSV text, or alarms[] array) directly into the active live Studio session with native StrLabelDT bilingual binding and official Hmi.Project.dll validation.",
                    new Dictionary<string, object>
                    {
                        ["sessionId"] = Str("Session ID returned by twp_session_open."),
                        ["csvPath"] = Str("Optional CSV file path."),
                        ["csvText"] = Str("Optional raw CSV text."),
                        ["alarms"] = ObjArr("Optional structured array of alarm objects."),
                        ["mode"] = Str("'replace' (default) or 'append'.")
                    }, "sessionId"),

                Tool("twp_session_find_registers", "Cross-reference search (Ctrl+F) for any PLC register across ALL screens and AlarmLogin entries in the active session, returning screen ID, control name, role, coordinates, and label.",
                    new Dictionary<string, object>
                    {
                        ["sessionId"] = Str("Session ID returned by twp_session_open."),
                        ["query"] = Str("Register query (e.g. 'D100', 'HD', 'M10', 'X0', or '' for all used registers)."),
                        ["exactMatch"] = Bool("True for exact register match; false (default) for contains/prefix search."),
                        ["includeAlarms"] = Bool("Include AlarmConfigProperty trigger registers (default true).")
                    }, "sessionId"),

                Tool("twp_session_replace_register", "PLC-style register find & replace (Ctrl+R) across multi-selected hits ('selected'), a single control binding ('single'), current screen ('screen'), or the entire project ('all', screens + alarms) with bit/word safety guard and official DLL validation.",
                    new Dictionary<string, object>
                    {
                        ["sessionId"] = Str("Session ID returned by twp_session_open."),
                        ["fromAddr"] = Str("Source PLC register address (e.g. 'D100'). Optional when scope='selected' and each target carries its own fromAddr."),
                        ["toAddr"] = Str("Target PLC register address (e.g. 'HD200')."),
                        ["scope"] = Str("'all' (default), 'screen', 'single', or 'selected'."),
                        ["winId"] = Int("Target screen ID when scope is 'screen' or 'single'."),
                        ["ctrlName"] = Str("Target control name when scope is 'single'."),
                        ["role"] = Str("Optional binding role when scope is 'single'."),
                        ["alarmIndex"] = Int("Optional alarm row index when scope is 'single' on an alarm entry."),
                        ["targets"] = ObjArr("Array of target match objects ({scope, winId, ctrlName, role, alarmIndex, fromAddr}) when scope='selected'."),
                        ["includeAlarms"] = Bool("Include AlarmConfigProperty when scope='all' (default true).")
                    }, "sessionId", "toAddr")
            };
        }

        private static Dictionary<string, object> Tool(string name, string desc, Dictionary<string, object> props, params string[] req)
        {
            var schema = new Dictionary<string, object>
            {
                ["type"] = "object",
                ["properties"] = props
            };
            if (req != null && req.Length > 0) schema["required"] = req;
            return new Dictionary<string, object>
            {
                ["name"] = name,
                ["description"] = desc,
                ["inputSchema"] = schema
            };
        }

        private static Dictionary<string, object> Str(string d) => new Dictionary<string, object> { ["type"] = "string", ["description"] = d };
        private static Dictionary<string, object> Int(string d) => new Dictionary<string, object> { ["type"] = "integer", ["description"] = d };
        private static Dictionary<string, object> Bool(string d) => new Dictionary<string, object> { ["type"] = "boolean", ["description"] = d };
        private static Dictionary<string, object> ArrInt(string d) => new Dictionary<string, object> { ["type"] = "array", ["items"] = new Dictionary<string, object> { ["type"] = "integer" }, ["description"] = d };
        private static Dictionary<string, object> ObjArr(string d) => new Dictionary<string, object> { ["type"] = "array", ["items"] = new Dictionary<string, object> { ["type"] = "object" }, ["description"] = d };
    }
}
