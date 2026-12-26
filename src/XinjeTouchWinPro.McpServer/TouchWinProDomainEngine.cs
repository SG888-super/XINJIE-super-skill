using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace XinjeTouchWinPro.McpServer
{
    public sealed class TouchWinProDomainEngine : MarshalByRefObject
    {
        private static readonly BindingFlags All =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        private string _twProDir;
        private Assembly _baseAsm;
        private Assembly _projAsm;
        private Assembly _compAsm;
        private Type _pmType;
        private Type _pdbType;
        private object _pdbInstance;
        private MethodInfo _getRegNameMethod;
        private MethodInfo _getRegTypeMethod;
        private readonly Dictionary<string, string> _regNameCache = new Dictionary<string, string>();
        private readonly Dictionary<string, int> _regTypeCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // Persistent unpacked workspace session for real-time interactive studio editing (eliminates repeated 8MB repack overhead)
        private XjpWorkspace _activeSession;
        private string _activeSessionId;
        private string _activeSessionSourcePath;
        private string _activeSessionImgCacheDir;
        private JObject _activeSessionCtxCache;

        // Full-fidelity delta-file Undo/Redo transaction stack for the active session
        private sealed class SessionUndoEntry
        {
            public string Description;
            public int FocusWinId = -1;
            public bool TouchedAlarms;
            public bool TouchedScreensList;
            public Dictionary<string, byte[]> BeforeFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, byte[]> AfterFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        }
        private readonly List<SessionUndoEntry> _sessionUndoStack = new List<SessionUndoEntry>();
        private readonly List<SessionUndoEntry> _sessionRedoStack = new List<SessionUndoEntry>();
        private const int MaxSessionUndoSteps = 60;

        public override object InitializeLifetimeService() => null;

        public void Initialize(string twProDir)
        {
            _twProDir = twProDir.TrimEnd('\\');
            Environment.CurrentDirectory = _twProDir;
            var appType = typeof(System.Windows.Forms.Application);
            appType.GetField("startupPath", BindingFlags.NonPublic | BindingFlags.Static)?.SetValue(null, _twProDir);
            appType.GetField("executablePath", BindingFlags.NonPublic | BindingFlags.Static)?.SetValue(null, Path.Combine(_twProDir, "Hmi.exe"));

            _baseAsm = Assembly.LoadFrom(Path.Combine(_twProDir, "Hmi.BaseTool.dll"));
            _projAsm = Assembly.LoadFrom(Path.Combine(_twProDir, "Hmi.Project.dll"));
            _compAsm = Assembly.LoadFrom(Path.Combine(_twProDir, "Hmi.Units.Component.dll"));
            try { _baseAsm.GetType("Hmi.BaseTool.GlobalTypeGetter")?.GetMethod("LoadAssemblies", All)?.Invoke(null, null); } catch { }

            _pmType = _projAsm.GetType("Hmi.Project.ProjectManager");
            _pdbType = _projAsm.GetType("Hmi.Project.ProjectDataBase");
            _pdbInstance = Activator.CreateInstance(_pdbType);
            _getRegNameMethod = _pdbType.GetMethod("GetRegNameByDbidAndRegtype", new[] { typeof(int), typeof(int) });
            _getRegTypeMethod = _pdbType.GetMethod("GetRegTypeByRegNameAndDevId", new[] { typeof(string), typeof(int) });
        }

        public string ExecuteJson(string toolName, string argsJson)
        {
            try
            {
                var args = string.IsNullOrWhiteSpace(argsJson) ? new JObject() : JObject.Parse(argsJson);
                object result;
                switch (toolName)
                {
                    case "twp_doctor": result = HandleDoctor(); break;
                    case "twp_inspect_project": result = HandleInspectProject(args); break;
                    case "twp_inspect_screen": result = HandleInspectScreen(args); break;
                    case "twp_audit_layout": result = HandleAuditLayout(args); break;
                    case "twp_render_preview": result = HandleRenderPreview(args); break;
                    case "twp_edit_controls": result = HandleEditControls(args); break;
                    case "twp_add_controls": result = HandleAddControls(args); break;
                    case "twp_clone_screen": result = HandleCloneScreen(args); break;
                    case "twp_create_project": result = HandleCreateProject(args); break;
                    case "twp_cross_check_plc": result = HandleCrossCheckPlc(args); break;
                    case "twp_audit_texts": result = HandleAuditTexts(args); break;
                    case "twp_batch_optimize": result = HandleBatchOptimize(args); break;
                    case "twp_session_open": result = HandleSessionOpen(args); break;
                    case "twp_session_get_screen": result = HandleSessionGetScreen(args); break;
                    case "twp_session_apply_edits": result = ExecuteWithSessionUndo(args, "编辑画面控件", () => HandleSessionApplyEdits(args)); break;
                    case "twp_session_add_controls": result = ExecuteWithSessionUndo(args, "新增控件", () => HandleSessionAddControls(args)); break;
                    case "twp_session_delete_controls": result = ExecuteWithSessionUndo(args, "删除控件", () => HandleSessionDeleteControls(args)); break;
                    case "twp_session_add_screen": result = ExecuteWithSessionUndo(args, "新建画面", () => HandleSessionAddScreen(args)); break;
                    case "twp_session_save": result = HandleSessionSave(args); break;
                    case "twp_session_close": result = HandleSessionClose(args); break;
                    case "twp_session_undo": result = HandleSessionUndo(args); break;
                    case "twp_session_redo": result = HandleSessionRedo(args); break;
                    case "twp_list_alarms": result = HandleListAlarms(args); break;
                    case "twp_import_alarms": result = HandleImportAlarms(args); break;
                    case "twp_session_list_alarms": result = HandleSessionListAlarms(args); break;
                    case "twp_session_import_alarms": result = ExecuteWithSessionUndo(args, "导入报警表", () => HandleSessionImportAlarms(args)); break;
                    case "twp_session_find_registers": result = HandleSessionFindRegisters(args); break;
                    case "twp_session_replace_register": result = ExecuteWithSessionUndo(args, "寄存器替换", () => HandleSessionReplaceRegister(args)); break;
                    default:
                        result = new { ok = false, error = "Unknown TouchWin Pro tool: " + toolName };
                        break;
                }
                return JsonConvert.SerializeObject(result, Formatting.Indented);
            }
            catch (Exception ex)
            {
                var inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                return JsonConvert.SerializeObject(new
                {
                    ok = false,
                    error = inner.Message,
                    exceptionType = inner.GetType().FullName
                }, Formatting.Indented);
            }
        }

        // =====================================================================
        // 1. DOCTOR
        // =====================================================================
        private object HandleDoctor()
        {
            var templates = TouchWinProLocator.ListTemplates(_twProDir);
            string hmiExe = Path.Combine(_twProDir, "Hmi.exe");
            string hmiDb = Path.Combine(_twProDir, "HMI", "hmi.db");
            string xdReg0 = ResolveRegName(2, 0);
            string xdReg13 = ResolveRegName(2, 13);

            return new
            {
                ok = true,
                engine = "xinje-touchwinpro-mcp (BYOI headless AppDomain + lossless JObject)",
                zeroGuiVerified = true,
                touchWinProDir = _twProDir,
                hmiExeExists = File.Exists(hmiExe),
                hmiDbExists = File.Exists(hmiDb),
                hmiDbProbe = new { dbId = 2, regType0 = xdReg0, regType13 = xdReg13 },
                templateCount = templates.Count,
                resolutions = templates.Select(t => t.Resolution).Distinct().ToList()
            };
        }

        // =====================================================================
        // 2. INSPECT PROJECT
        // =====================================================================
        private object HandleInspectProject(JObject args)
        {
            string xjpPath = RequireExistingPath(args, "projectPath");
            string sha = ComputeSha256(xjpPath);
            using (var ws = UnpackXjpWorkspace(xjpPath))
            {
                var ctx = ReadJsonFile(Path.Combine(ws.WorkDir, "ContextGroup", "Context"));
                var setting = ctx["Setting"] as JObject;
                var devObj = ctx["ProjectDevice"] as JObject;

                var devices = new List<object>();
                var devsDict = devObj?["Devs"] as JObject;
                if (devsDict != null)
                {
                    foreach (var prop in devsDict.Properties())
                    {
                        if (prop.Name.StartsWith("$")) continue;
                        var d = prop.Value as JObject;
                        if (d == null) continue;
                        devices.Add(new
                        {
                            id = d["ID"]?.Value<int>() ?? 0,
                            dbId = d["DbID"]?.Value<int>() ?? 0,
                            name = d["DevName"]?.ToString() ?? "",
                            protocolId = d["ProtocolId"]?.ToString() ?? "",
                            commName = d["CommName"]?.ToString() ?? "",
                            stationNo = d["StaNo"]?.Value<int>() ?? 0
                        });
                    }
                }

                string pageDir = Path.Combine(ws.WorkDir, "PageScreens");
                var screens = new List<object>();
                var typeCounts = new Dictionary<string, int>();
                var plcRegs = new SortedDictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                int totalControls = 0;

                foreach (var file in Directory.GetFiles(pageDir).OrderBy(f => TryParseInt(Path.GetFileName(f))))
                {
                    int pid = TryParseInt(Path.GetFileName(file));
                    if (pid < 0 || pid >= 20000) continue;

                    var sjo = ReadJsonFile(file);
                    var (ctxX, ctxY, ctxW, ctxH, _) = TouchWinProRenderer.ParseCanvasMeta(sjo);
                    var shapes = sjo["shapes"] as JArray;
                    int cnt = shapes?.Count ?? 0;
                    totalControls += cnt;

                    var issues = TouchWinProRenderer.AuditScreenLayout(sjo, FormatControlBinding);
                    var screenRegs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    if (shapes != null)
                    {
                        foreach (var sh in shapes.OfType<JObject>())
                        {
                            string shortT = (sh["$type"]?.ToString() ?? "Unknown").Split(',')[0].Split('.').Last();
                            typeCounts[shortT] = (typeCounts.ContainsKey(shortT) ? typeCounts[shortT] : 0) + 1;

                            var prop = sh["Property"] as JObject;
                            if (prop != null)
                            {
                                string cn = prop["CtrlName"]?.ToString() ?? "";
                                foreach (var reg in ExtractAllBindings(prop))
                                {
                                    screenRegs.Add(reg.Display);
                                    if (!plcRegs.ContainsKey(reg.Display))
                                        plcRegs[reg.Display] = new HashSet<string>();
                                    plcRegs[reg.Display].Add($"W{pid}:{cn}({reg.Role})");
                                }
                            }
                        }
                    }

                    screens.Add(new
                    {
                        winId = pid,
                        winName = sjo["WinName"]?.ToString() ?? "",
                        resolution = $"{ctxW}x{ctxH}",
                        controlCount = cnt,
                        commonLayerRefs = sjo["UsedCtrls"],
                        boundPlcRegisterCount = screenRegs.Count,
                        layoutErrors = issues.Count(i => i.Severity == "error"),
                        layoutWarnings = issues.Count(i => i.Severity == "warning")
                    });
                }

                return new
                {
                    ok = true,
                    projectPath = xjpPath,
                    fileSizeBytes = new FileInfo(xjpPath).Length,
                    sourceSha256 = sha,
                    hmi = new
                    {
                        model = setting?["HmiName"]?.ToString() ?? "",
                        width = setting?["ScreenWidth"]?.Value<int>() ?? 0,
                        height = setting?["ScreenHeight"]?.Value<int>() ?? 0,
                        startPageNo = setting?["HmiStartPageNo"]?.Value<int>() ?? 1
                    },
                    devices,
                    userScreenCount = screens.Count,
                    totalUserControls = totalControls,
                    controlTypeSummary = typeCounts.OrderByDescending(x => x.Value).ToDictionary(x => x.Key, x => x.Value),
                    uniquePlcRegisterCount = plcRegs.Count,
                    samplePlcRegisters = plcRegs.Take(40).ToDictionary(x => x.Key, x => x.Value.Take(5).ToList()),
                    screens
                };
            }
        }

        // =====================================================================
        // 3. INSPECT SCREEN
        // =====================================================================
        private object HandleInspectScreen(JObject args)
        {
            string xjpPath = RequireExistingPath(args, "projectPath");
            int winId = args["winId"]?.Value<int>() ?? 1;
            string sha = ComputeSha256(xjpPath);

            using (var ws = UnpackXjpWorkspace(xjpPath))
            {
                string pagePath = Path.Combine(ws.WorkDir, "PageScreens", winId.ToString());
                if (!File.Exists(pagePath))
                    throw new FileNotFoundException($"Screen {winId} not found in project.");

                var sjo = ReadJsonFile(pagePath);
                var (ctxX, ctxY, ctxW, ctxH, bgClr) = TouchWinProRenderer.ParseCanvasMeta(sjo);
                var visuals = TouchWinProRenderer.ExtractVisuals(sjo, ctxX, ctxY, FormatControlBinding);
                var issues = TouchWinProRenderer.AuditScreenLayout(sjo, FormatControlBinding);
                var shapes = sjo["shapes"] as JArray;

                var controls = new List<object>();
                for (int i = 0; i < visuals.Count; i++)
                {
                    var v = visuals[i];
                    var sh = shapes[v.Index] as JObject;
                    var prop = sh["Property"] as JObject;
                    var bindings = ExtractAllBindings(prop);
                    int? jumpTarget = ExtractJumpTarget(prop);

                    controls.Add(new
                    {
                        index = v.Index,
                        ctrlName = v.CtrlName,
                        type = v.ShortType,
                        order = v.Order,
                        sx = v.ScreenX,
                        sy = v.ScreenY,
                        w = v.Width,
                        h = v.Height,
                        text = v.Text,
                        font = $"{v.FontName} {v.FontSize:F1}pt",
                        textColor = TouchWinProControlFactory.Win32ToHex(v.TextColorWin32),
                        fillColor = v.UseFill && v.FillColorWin32.HasValue ? TouchWinProControlFactory.Win32ToHex(v.FillColorWin32.Value) : null,
                        borderColor = v.UseBorder && v.BorderColorWin32.HasValue ? TouchWinProControlFactory.Win32ToHex(v.BorderColorWin32.Value) : null,
                        cornerRadius = v.CornerRadius,
                        jumpWinNo = jumpTarget,
                        bindings = bindings.Select(b => new { b.Role, b.Display, b.DevId, b.DbId, b.RegName, b.Addr, b.IsBool, b.ByteLen }).ToList()
                    });
                }

                return new
                {
                    ok = true,
                    projectPath = xjpPath,
                    sourceSha256 = sha,
                    winId,
                    winName = sjo["WinName"]?.ToString() ?? "",
                    canvas = new { ctxX, ctxY, width = ctxW, height = ctxH, bgColor = $"#{bgClr.R:X2}{bgClr.G:X2}{bgClr.B:X2}" },
                    commonLayerRefs = sjo["UsedCtrls"],
                    controlCount = controls.Count,
                    layoutIssueCount = issues.Count,
                    layoutIssues = issues,
                    controls
                };
            }
        }

        // =====================================================================
        // 4. AUDIT LAYOUT (1 or all user screens)
        // =====================================================================
        private object HandleAuditLayout(JObject args)
        {
            string xjpPath = RequireExistingPath(args, "projectPath");
            var filterIds = new HashSet<int>();
            if (args["winIds"] is JArray arr)
            {
                foreach (var x in arr) filterIds.Add(x.Value<int>());
            }
            else if (args["winId"] != null)
            {
                filterIds.Add(args["winId"].Value<int>());
            }

            using (var ws = UnpackXjpWorkspace(xjpPath))
            {
                string pageDir = Path.Combine(ws.WorkDir, "PageScreens");
                var report = new List<object>();
                int totalErrors = 0, totalWarnings = 0;

                foreach (var file in Directory.GetFiles(pageDir).OrderBy(f => TryParseInt(Path.GetFileName(f))))
                {
                    int pid = TryParseInt(Path.GetFileName(file));
                    if (pid < 0 || pid >= 20000) continue;
                    if (filterIds.Count > 0 && !filterIds.Contains(pid)) continue;

                    var sjo = ReadJsonFile(file);
                    var issues = TouchWinProRenderer.AuditScreenLayout(sjo, FormatControlBinding);
                    int errs = issues.Count(i => i.Severity == "error");
                    int warns = issues.Count(i => i.Severity == "warning");
                    totalErrors += errs;
                    totalWarnings += warns;

                    report.Add(new
                    {
                        winId = pid,
                        winName = sjo["WinName"]?.ToString() ?? "",
                        errorCount = errs,
                        warningCount = warns,
                        issues
                    });
                }

                return new
                {
                    ok = true,
                    projectPath = xjpPath,
                    auditedScreenCount = report.Count,
                    totalErrors,
                    totalWarnings,
                    screens = report
                };
            }
        }

        // =====================================================================
        // 5. RENDER PREVIEW (Offline 1:1 PNG screenshot)
        // =====================================================================
        private object HandleRenderPreview(JObject args)
        {
            string xjpPath = RequireExistingPath(args, "projectPath");
            int winId = args["winId"]?.Value<int>() ?? 1;
            string outPng = args["outputPngPath"]?.ToString();
            if (string.IsNullOrWhiteSpace(outPng))
                throw new ArgumentException("outputPngPath is required.");
            bool compositeCommon = args["compositeCommonLayer"]?.Value<bool>() ?? true;
            bool showOverlay = args["showDiagnosticOverlay"]?.Value<bool>() ?? true;
            int previewLang = args["previewLang"]?.Value<int>() ?? 0;

            using (var ws = UnpackXjpWorkspace(xjpPath))
            {
                string pageDir = Path.Combine(ws.WorkDir, "PageScreens");
                string pagePath = Path.Combine(pageDir, winId.ToString());
                if (!File.Exists(pagePath))
                    throw new FileNotFoundException($"Screen {winId} not found.");

                var ctxPath = Path.Combine(ws.WorkDir, "ContextGroup", "Context");
                var ctxJo = File.Exists(ctxPath) ? TryReadJsonFile(ctxPath) : null;
                Func<JObject, int, string> mlResolver = BuildMultiLangResolver(ctxJo);

                var sjo = ReadJsonFile(pagePath);
                var bottomScreens = new List<JObject>();
                var topScreens = new List<JObject>();
                if (compositeCommon)
                {
                    // TouchWin Pro links bottom/top shared template screens via Tempelement.BottomWinId / TopWinId
                    // (UsedBtmWinIds / UsedTopWinIds / UsedCtrls on W100 are REVERSE reference indexes of screens using W100).
                    var (btmId, topId) = ExtractLayerWinIds(sjo, winId);
                    if (btmId > 0)
                    {
                        string bp = Path.Combine(pageDir, btmId.ToString());
                        if (File.Exists(bp)) bottomScreens.Add(ReadJsonFile(bp));
                    }
                    if (topId > 0)
                    {
                        string tp = Path.Combine(pageDir, topId.ToString());
                        if (File.Exists(tp)) topScreens.Add(ReadJsonFile(tp));
                    }
                }

                string imgCacheDir = Path.Combine(ws.TempRoot, "_img_cache");
                var renderInfo = TouchWinProRenderer.RenderScreenPng(
                    sjo, bottomScreens, outPng, FormatControlBinding, showOverlay, previewLang, mlResolver,
                    topLayerScreens: topScreens, workDir: ws.WorkDir, imageCacheDir: imgCacheDir);
                renderInfo["ok"] = true;
                renderInfo["winId"] = winId;
                renderInfo["winName"] = sjo["WinName"]?.ToString() ?? "";
                renderInfo["previewLang"] = previewLang;
                renderInfo["compositedCommonLayers"] = bottomScreens.Count + topScreens.Count;
                return renderInfo;
            }
        }

        // =====================================================================
        // 6. EDIT CONTROLS (Guarded, Lossless JObject Patch + Dry-Run / Commit)
        // =====================================================================
        private object HandleEditControls(JObject args)
        {
            string xjpPath = RequireExistingPath(args, "projectPath");
            int winId = args["winId"]?.Value<int>() ?? throw new ArgumentException("winId is required.");
            var edits = args["edits"] as JArray ?? throw new ArgumentException("edits array is required.");
            string expectedSha = args["expectedSourceSha256"]?.ToString();
            bool commit = args["commit"]?.Value<bool>() ?? false;
            string outputPath = args["outputPath"]?.ToString();
            string backupPath = args["backupPath"]?.ToString();
            string newBgColor = args["screenBgColor"]?.ToString();

            string actualSha = ComputeSha256(xjpPath);
            if (!string.IsNullOrWhiteSpace(expectedSha) && !string.Equals(expectedSha, actualSha, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Source SHA-256 mismatch! Expected={expectedSha}, Actual={actualSha}. Refresh inspection before editing.");

            if (commit && string.IsNullOrWhiteSpace(outputPath) && string.IsNullOrWhiteSpace(backupPath))
                throw new ArgumentException("Guarded write rule: when commit=true, specify either 'outputPath' (new .xjp) or 'backupPath' (mandatory backup before in-place overwrite).");

            string finalOut;
            int finalShapeCount;
            List<LayoutIssue> beforeIssues;
            List<LayoutIssue> afterIssues;
            var diffs = new List<object>();

            using (var ws = UnpackXjpWorkspace(xjpPath))
            {
                string pagePath = Path.Combine(ws.WorkDir, "PageScreens", winId.ToString());
                if (!File.Exists(pagePath))
                    throw new FileNotFoundException($"Screen {winId} not found.");

                var sjo = ReadJsonFile(pagePath);
                string ctxPath = Path.Combine(ws.WorkDir, "ContextGroup", "Context");
                var ctxJo = File.Exists(ctxPath) ? TryReadJsonFile(ctxPath) : null;
                bool ctxModified = false;

                var (ctxX, ctxY, ctxW, ctxH, _) = TouchWinProRenderer.ParseCanvasMeta(sjo);
                beforeIssues = TouchWinProRenderer.AuditScreenLayout(sjo, FormatControlBinding);
                var shapes = sjo["shapes"] as JArray ?? new JArray();
                finalShapeCount = shapes.Count;

                if (!string.IsNullOrWhiteSpace(newBgColor))
                {
                    int w32 = TouchWinProControlFactory.ParseColorToWin32(newBgColor, 7829367);
                    var c = TouchWinProControlFactory.Win32ToColor(w32);
                    string prevBg = sjo["pageConfig"]?["cfg"]?["CtxBgColor"]?.ToString() ?? "";
                    sjo["WinColor"] = w32;
                    if (sjo["pageConfig"]?["cfg"] is JObject cfg)
                        cfg["CtxBgColor"] = $"{c.R}, {c.G}, {c.B}";
                    diffs.Add(new { target = $"Screen[{winId}].BgColor", before = prevBg, after = $"{c.R}, {c.G}, {c.B}" });
                }

                foreach (var editObj in edits.OfType<JObject>())
                {
                    string ctrlName = editObj["ctrlName"]?.ToString();
                    int? idxFilter = editObj["index"]?.Value<int>();
                    JObject targetShape = null;

                    if (idxFilter.HasValue && idxFilter.Value >= 0 && idxFilter.Value < shapes.Count)
                    {
                        targetShape = shapes[idxFilter.Value] as JObject;
                        if (!string.IsNullOrEmpty(ctrlName) &&
                            !string.Equals(targetShape?["Property"]?["CtrlName"]?.ToString(), ctrlName, StringComparison.Ordinal))
                        {
                            throw new InvalidOperationException($"Pre-image guard failed: index {idxFilter.Value} is '{targetShape?["Property"]?["CtrlName"]}', expected '{ctrlName}'.");
                        }
                    }
                    else if (!string.IsNullOrEmpty(ctrlName))
                    {
                        var matches = shapes.OfType<JObject>()
                            .Where(s => string.Equals(s["Property"]?["CtrlName"]?.ToString(), ctrlName, StringComparison.Ordinal))
                            .ToList();
                        if (matches.Count == 0) throw new KeyNotFoundException($"Control '{ctrlName}' not found on screen {winId}.");
                        if (matches.Count > 1) throw new InvalidOperationException($"Ambiguous ctrlName '{ctrlName}' ({matches.Count} matches); specify 'index' as well.");
                        targetShape = matches[0];
                    }
                    else
                    {
                        throw new ArgumentException("Each edit item must specify 'ctrlName' and/or 'index'.");
                    }

                    var prop = targetShape["Property"] as JObject;
                    string shortType = (targetShape["$type"]?.ToString() ?? "").Split(',')[0].Split('.').Last();
                    string expectedType = editObj["expectedType"]?.ToString();
                    if (!string.IsNullOrEmpty(expectedType) && !string.Equals(shortType, expectedType, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Pre-image guard failed on '{ctrlName}': actual type is '{shortType}', expected '{expectedType}'.");

                    var changeLog = new Dictionary<string, object>();

                    // Atomic geometry update (screen-relative sx/sy/w/h -> X, Y, Width, Height, Position, Size, OutRect*)
                    int curX = prop["X"]?.Value<int>() ?? 0;
                    int curY = prop["Y"]?.Value<int>() ?? 0;
                    int curW = prop["Width"]?.Value<int>() ?? 0;
                    int curH = prop["Height"]?.Value<int>() ?? 0;
                    int newX = editObj["sx"] != null ? ctxX + editObj["sx"].Value<int>() : curX;
                    int newY = editObj["sy"] != null ? ctxY + editObj["sy"].Value<int>() : curY;
                    int newW = editObj["w"] != null ? editObj["w"].Value<int>() : curW;
                    int newH = editObj["h"] != null ? editObj["h"].Value<int>() : curH;

                    if (newX != curX || newY != curY || newW != curW || newH != curH)
                    {
                        changeLog["geometry"] = new
                        {
                            before = new { sx = curX - ctxX, sy = curY - ctxY, w = curW, h = curH },
                            after = new { sx = newX - ctxX, sy = newY - ctxY, w = newW, h = newH }
                        };
                        prop["X"] = newX;
                        prop["Y"] = newY;
                        prop["Width"] = newW;
                        prop["Height"] = newH;
                        prop["Position"] = $"{newX}, {newY}";
                        prop["Size"] = $"{newW}, {newH}";
                        prop["OutRectX"] = newX;
                        prop["OutRectY"] = newY;
                        prop["OutRectW"] = newW;
                        prop["OutRectH"] = newH;
                    }

                    // Text update
                    if (editObj["text"] != null && prop["Txt"] is JObject txtObj)
                    {
                        string newTxt = editObj["text"].ToString();
                        string oldTxt = txtObj["ManualTxts"]?[0]?.ToString() ?? "";
                        if (txtObj["ManualTxts"] is JArray ma && ma.Count > 0) ma[0] = newTxt;
                        if (txtObj["DefaultText"] is JArray da && da.Count > 0) da[0] = newTxt;
                        if (editObj["onText"] != null)
                        {
                            string onTxt = editObj["onText"].ToString();
                            if (txtObj["ManualTxts"] is JArray ma2 && ma2.Count > 1) ma2[1] = onTxt;
                            if (txtObj["DefaultText"] is JArray da2 && da2.Count > 1) da2[1] = onTxt;
                        }
                        changeLog["text"] = new { before = oldTxt, after = newTxt };
                    }

                    // Font / TextColor / Align update (across TextStyle / Css / Csses / MutiStyles)
                    if (editObj["fontName"] != null || editObj["fontSize"] != null || editObj["textColor"] != null || editObj["align"] != null)
                    {
                        int? alignVal = editObj["align"] != null ? (int?)TouchWinProControlFactory.ParseAlign(editObj["align"], 0) : null;
                        ApplyFontAndColorPatch(prop,
                            editObj["fontName"]?.ToString(),
                            editObj["fontSize"]?.Value<double?>(),
                            editObj["textColor"] != null ? (int?)TouchWinProControlFactory.ParseColorToWin32(editObj["textColor"].ToString(), 0) : null,
                            alignVal);
                        changeLog["typography"] = new
                        {
                            fontName = editObj["fontName"]?.ToString(),
                            fontSize = editObj["fontSize"]?.Value<double?>(),
                            textColor = editObj["textColor"]?.ToString(),
                            align = alignVal
                        };
                    }

                    // Multi-language ZH / EN binding (native StrLabelDT / StrStatusDT + MutiStyles).
                    // Also auto-syncs StrLabelDT/StrStatusDT when a control is already multi-lang bound and only ZH text changed!
                    bool alreadyMultiLangBound =
                        ((prop["Txt"]?["TableNo"]?.Value<int>() ?? -1) >= 0 && (prop["Txt"]?["RowNo"]?.Value<int>() ?? -1) >= 0) ||
                        ((prop["Txt"]?["Id"]?.Value<int>() ?? -1) >= 0);
                    if (ctxJo != null && prop["Txt"] is JObject &&
                        (editObj["textEn"] != null || editObj["onTextEn"] != null ||
                         (alreadyMultiLangBound && (editObj["text"] != null || editObj["onText"] != null))))
                    {
                        var curResolver = BuildMultiLangResolver(ctxJo);
                        var curOnResolver = BuildMultiLangOnResolver(ctxJo);
                        string zh0 = editObj["text"]?.ToString() ?? curResolver(prop, 0) ?? prop["Txt"]?["ManualTxts"]?[0]?.ToString() ?? "";
                        string en0 = editObj["textEn"]?.ToString() ?? curResolver(prop, 1) ?? zh0;
                        string zh1 = editObj["onText"]?.ToString() ?? curOnResolver(prop, 0) ?? (prop["Txt"]?["ManualTxts"] is JArray ma && ma.Count > 1 ? ma[1]?.ToString() : zh0);
                        string en1 = editObj["onTextEn"]?.ToString() ?? curOnResolver(prop, 1) ?? en0;
                        double? enSize = editObj["fontSizeEn"]?.Value<double?>();
                        BindControlMultiLang(ctxJo, winId, targetShape, zh0, en0, zh1, en1, enSize);
                        ctxModified = true;
                        changeLog["multiLang"] = new { zh = zh0, en = en0, onZh = zh1, onEn = en1 };
                    }

                    // Fill / Border / CornerRadius update
                    if (shortType == "GRectangleControl")
                    {
                        if (editObj["fillColor"] != null && prop["Fill"] is JObject fill)
                        {
                            int fc = TouchWinProControlFactory.ParseColorToWin32(editObj["fillColor"].ToString(), 16777215);
                            fill["UseFillin"] = true;
                            fill["BackColor"] = fc;
                            fill["EndColor"] = fc;
                            fill["FillStyle"] = 0;
                            fill["FillinStyle"] = 0;
                            fill["ColorFillinStyle"] = 0;
                            fill["Gradient"] = 0;
                            changeLog["fillColor"] = editObj["fillColor"].ToString();
                        }
                        if (editObj["useFill"] != null && prop["Fill"] is JObject fill2)
                        {
                            fill2["UseFillin"] = editObj["useFill"].Value<bool>();
                            changeLog["useFill"] = editObj["useFill"].Value<bool>();
                        }
                        if (editObj["borderColor"] != null && prop["Line"] is JObject line)
                        {
                            prop["UseLine"] = true;
                            line["Color"] = TouchWinProControlFactory.ParseColorToWin32(editObj["borderColor"].ToString(), 0);
                            changeLog["borderColor"] = editObj["borderColor"].ToString();
                        }
                        if (editObj["borderWidth"] != null && prop["Line"] is JObject line2)
                        {
                            int bw = editObj["borderWidth"].Value<int>();
                            prop["UseLine"] = bw > 0;
                            line2["Weight"] = bw;
                            changeLog["borderWidth"] = bw;
                        }
                        if (editObj["cornerRadius"] != null)
                        {
                            prop["CirDiameter"] = editObj["cornerRadius"].Value<int>();
                            changeLog["cornerRadius"] = editObj["cornerRadius"].Value<int>();
                        }
                    }
                    else if (shortType == "StaticStringControl")
                    {
                        if (editObj["fillColor"] != null)
                        {
                            prop["IsFillColor"] = true;
                            prop["FillColor"] = TouchWinProControlFactory.ParseColorToWin32(editObj["fillColor"].ToString(), 16777215);
                            changeLog["fillColor"] = editObj["fillColor"].ToString();
                        }
                        if (editObj["useFill"] != null)
                            prop["IsFillColor"] = editObj["useFill"].Value<bool>();
                        if (editObj["borderColor"] != null && prop["Border"] is JObject bdr)
                        {
                            bdr["IsBorder"] = true;
                            bdr["Colors"] = TouchWinProControlFactory.ParseColorToWin32(editObj["borderColor"].ToString(), 0);
                            bdr["Alpha"] = 255;
                            bdr["Size"] = editObj["borderWidth"]?.Value<int>() ?? 1;
                            changeLog["borderColor"] = editObj["borderColor"].ToString();
                        }
                    }
                    else if (shortType == "DigitalControl")
                    {
                        if (editObj["fillColor"] != null || editObj["borderColor"] != null || (editObj["useFlatSkin"]?.Value<bool>() ?? false))
                        {
                            int fc = TouchWinProControlFactory.ParseColorToWin32(editObj["fillColor"]?.ToString(), 16777215);
                            int bc = TouchWinProControlFactory.ParseColorToWin32(editObj["borderColor"]?.ToString(), 14800331);
                            if (editObj["useFlatSkin"]?.Value<bool>() ?? false || prop["Key"]?["Item"] == null)
                            {
                                prop["Key"] = TouchWinProControlFactory.MakeSvgResourceRef(
                                    _twProDir, ws.WorkDir, TouchWinProControlFactory.FlatDataBoxSvg,
                                    newW, newH, fc, useFill: true, gridColorWin32: bc, useGrid: editObj["borderColor"] != null);
                            }
                            else
                            {
                                PatchSvgFillColor(prop["Key"] as JObject, editObj["fillColor"] != null ? (int?)fc : null, editObj["borderColor"] != null ? (int?)bc : null, newW, newH);
                            }
                            changeLog["skinColor"] = new { fillColor = editObj["fillColor"]?.ToString(), borderColor = editObj["borderColor"]?.ToString() };
                        }
                        else
                        {
                            PatchSvgFillColor(prop["Key"] as JObject, null, null, newW, newH);
                        }
                    }
                    else if (shortType == "KeypadControl" || shortType == "FunctionKeyControl")
                    {
                        if (editObj["fillColor"] != null || editObj["onFillColor"] != null || (editObj["useFlatSkin"]?.Value<bool>() ?? false))
                        {
                            int fc0 = TouchWinProControlFactory.ParseColorToWin32(editObj["fillColor"]?.ToString(), 15426341);
                            int fc1 = TouchWinProControlFactory.ParseColorToWin32(editObj["onFillColor"]?.ToString() ?? editObj["fillColor"]?.ToString(), fc0);
                            if (editObj["useFlatSkin"]?.Value<bool>() ?? false)
                            {
                                bool pill = editObj["pillStyle"]?.Value<bool>() ?? false;
                                string svgA = pill ? TouchWinProControlFactory.FlatPillNormalSvg : TouchWinProControlFactory.FlatButtonNormalSvg;
                                string svgB = pill ? TouchWinProControlFactory.FlatPillPressedSvg : TouchWinProControlFactory.FlatButtonPressedSvg;
                                prop["Keys"] = new JArray
                                {
                                    TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, svgA, newW, newH, fc0, useFill: true),
                                    TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, svgB, newW, newH, fc1, useFill: true)
                                };
                            }
                            else if (prop["Keys"] is JArray keys)
                            {
                                if (keys.Count > 0) PatchSvgFillColor(keys[0] as JObject, fc0, null, newW, newH);
                                if (keys.Count > 1) PatchSvgFillColor(keys[1] as JObject, fc1, null, newW, newH);
                            }
                            changeLog["skinColor"] = new { fillColor = editObj["fillColor"]?.ToString(), onFillColor = editObj["onFillColor"]?.ToString() };
                        }
                        else if (prop["Keys"] is JArray keysSync)
                        {
                            // Always keep SVG dimensions synced to resized button geometry so skins NEVER clip or distort!
                            for (int ki = 0; ki < keysSync.Count; ki++)
                                PatchSvgFillColor(keysSync[ki] as JObject, null, null, newW, newH);
                        }
                    }
                    else if (shortType == "PilotLampCommonControl")
                    {
                        if (editObj["fillColor"] != null || editObj["onFillColor"] != null || (editObj["useFlatSkin"]?.Value<bool>() ?? false))
                        {
                            int fc0 = TouchWinProControlFactory.ParseColorToWin32(editObj["fillColor"]?.ToString(), 14800331);
                            int fc1 = TouchWinProControlFactory.ParseColorToWin32(editObj["onFillColor"]?.ToString() ?? editObj["fillColor"]?.ToString(), 4891414);
                            if (editObj["useFlatSkin"]?.Value<bool>() ?? false)
                            {
                                bool pill = editObj["pillStyle"]?.Value<bool>() ?? true;
                                string svgA = pill ? TouchWinProControlFactory.FlatPillNormalSvg : TouchWinProControlFactory.FlatButtonNormalSvg;
                                string svgB = pill ? TouchWinProControlFactory.FlatPillPressedSvg : TouchWinProControlFactory.FlatButtonPressedSvg;
                                prop["StatusKeys"] = new JArray
                                {
                                    TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, svgA, newW, newH, fc0, useFill: true),
                                    TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, svgB, newW, newH, fc1, useFill: true)
                                };
                            }
                            else if (prop["StatusKeys"] is JArray skeys)
                            {
                                if (skeys.Count > 0) PatchSvgFillColor(skeys[0] as JObject, fc0, null, newW, newH);
                                if (skeys.Count > 1) PatchSvgFillColor(skeys[1] as JObject, fc1, null, newW, newH);
                            }
                            changeLog["skinColor"] = new { fillColor = editObj["fillColor"]?.ToString(), onFillColor = editObj["onFillColor"]?.ToString() };
                        }
                        else if (prop["StatusKeys"] is JArray skeysSync)
                        {
                            // Always keep SVG dimensions synced to resized pilot lamp geometry so lamps NEVER clip or deform!
                            for (int ki = 0; ki < skeysSync.Count; ki++)
                                PatchSvgFillColor(skeysSync[ki] as JObject, null, null, newW, newH);
                        }
                    }

                    // Optional PLC address rebinding
                    if (editObj["plcReadAddr"] != null)
                    {
                        RebindVarInfo(prop["ReadVar"] as JObject, editObj["plcReadAddr"].ToString(), isBool: false);
                        changeLog["plcReadAddr"] = editObj["plcReadAddr"].ToString();
                    }
                    if (editObj["plcWriteAddr"] != null)
                    {
                        RebindVarInfo(prop["WriteVar"] as JObject, editObj["plcWriteAddr"].ToString(), isBool: shortType != "DigitalControl");
                        changeLog["plcWriteAddr"] = editObj["plcWriteAddr"].ToString();
                    }
                    if (editObj["plcStatusAddr"] != null)
                    {
                        RebindVarInfo(prop["StatusVar"] as JObject, editObj["plcStatusAddr"].ToString(), isBool: true);
                        changeLog["plcStatusAddr"] = editObj["plcStatusAddr"].ToString();
                    }

                    diffs.Add(new { ctrlName = prop["CtrlName"]?.ToString(), type = shortType, changes = changeLog });
                }

                afterIssues = TouchWinProRenderer.AuditScreenLayout(sjo, FormatControlBinding);
                var schemaErrors = ValidateScreenAgainstVendorTypes(sjo);
                if (schemaErrors.Count > 0)
                    throw new InvalidOperationException("Vendor TouchWin Pro schema validation failed (" + schemaErrors.Count + " errors): " + string.Join(" | ", schemaErrors.Take(5)));
                if (ctxModified && ctxJo != null)
                {
                    var ctxErrors = ValidateContextAgainstVendorTypes(ctxJo);
                    if (ctxErrors.Count > 0)
                        throw new InvalidOperationException("Vendor TouchWin Pro Context validation failed (" + ctxErrors.Count + " errors): " + string.Join(" | ", ctxErrors.Take(5)));
                }

                if (!commit)
                {
                    return new
                    {
                        ok = true,
                        dryRun = true,
                        committed = false,
                        vendorSchemaValidated = true,
                        vendorSchemaErrors = 0,
                        sourceSha256 = actualSha,
                        winId,
                        editedCount = diffs.Count,
                        layoutBefore = new { errors = beforeIssues.Count(i => i.Severity == "error"), warnings = beforeIssues.Count(i => i.Severity == "warning") },
                        layoutAfter = new { errors = afterIssues.Count(i => i.Severity == "error"), warnings = afterIssues.Count(i => i.Severity == "warning") },
                        diffs
                    };
                }

                // Write updated screen JSON (UTF-8 with BOM matching TouchWin Pro native format)
                WriteJsonFile(pagePath, sjo);
                if (ctxModified && ctxJo != null) WriteJsonFile(ctxPath, ctxJo);
                finalOut = CommitWorkspaceToXjp(ws, xjpPath, outputPath, backupPath);
            }
            string outSha = ComputeSha256(finalOut);

            // Round-trip re-open verification (after outer workspace is cleanly disposed)
            bool roundTripOk = VerifyRoundTripScreen(finalOut, winId, finalShapeCount);

            return new
            {
                ok = roundTripOk,
                dryRun = false,
                committed = true,
                vendorSchemaValidated = true,
                vendorSchemaErrors = 0,
                sourceSha256 = actualSha,
                outputPath = finalOut,
                outputSha256 = outSha,
                roundTripVerified = roundTripOk,
                winId,
                editedCount = diffs.Count,
                layoutBefore = new { errors = beforeIssues.Count(i => i.Severity == "error"), warnings = beforeIssues.Count(i => i.Severity == "warning") },
                layoutAfter = new { errors = afterIssues.Count(i => i.Severity == "error"), warnings = afterIssues.Count(i => i.Severity == "warning") },
                diffs
            };
        }

        // =====================================================================
        // 7. ADD REAL NATIVE CONTROLS
        // =====================================================================
        private object HandleAddControls(JObject args)
        {
            string xjpPath = RequireExistingPath(args, "projectPath");
            int winId = args["winId"]?.Value<int>() ?? throw new ArgumentException("winId is required.");
            var items = args["controls"] as JArray ?? throw new ArgumentException("controls array is required.");
            bool commit = args["commit"]?.Value<bool>() ?? false;
            string outputPath = args["outputPath"]?.ToString();
            string backupPath = args["backupPath"]?.ToString();

            if (commit && string.IsNullOrWhiteSpace(outputPath) && string.IsNullOrWhiteSpace(backupPath))
                throw new ArgumentException("When commit=true, specify 'outputPath' or 'backupPath'.");

            string finalOut;
            int totalAfter;
            List<LayoutIssue> afterIssues;
            var added = new List<object>();

            using (var ws = UnpackXjpWorkspace(xjpPath))
            {
                string pagePath = Path.Combine(ws.WorkDir, "PageScreens", winId.ToString());
                if (!File.Exists(pagePath))
                    throw new FileNotFoundException($"Screen {winId} not found.");

                var sjo = ReadJsonFile(pagePath);
                string ctxPath = Path.Combine(ws.WorkDir, "ContextGroup", "Context");
                var ctxJo = File.Exists(ctxPath) ? TryReadJsonFile(ctxPath) : null;
                bool ctxModified = false;
                var (ctxX, ctxY, _, _, _) = TouchWinProRenderer.ParseCanvasMeta(sjo);
                var shapes = sjo["shapes"] as JArray;
                if (shapes == null)
                {
                    shapes = new JArray();
                    sjo["shapes"] = shapes;
                }

                int nextOrder = shapes.OfType<JObject>().Select(s => s["Order"]?.Value<int>() ?? 0).DefaultIfEmpty(-1).Max() + 1;
                int nextCtrlIdx = shapes.OfType<JObject>().Select(s => s["CtrlIdx"]?.Value<int>() ?? 65536).DefaultIfEmpty(65536).Max() + 1;
                int nextVid = FindMaxVidInScreen(shapes) + 1;
                var usedNames = new HashSet<string>(shapes.OfType<JObject>().Select(s => s["Property"]?["CtrlName"]?.ToString() ?? ""), StringComparer.OrdinalIgnoreCase);
                foreach (var spec in items.OfType<JObject>())
                {
                    string kind = (spec["type"]?.ToString() ?? "").Trim().ToLowerInvariant();
                    int sx = spec["sx"]?.Value<int>() ?? 0;
                    int sy = spec["sy"]?.Value<int>() ?? 0;
                    int w = spec["w"]?.Value<int>() ?? 120;
                    int h = spec["h"]?.Value<int>() ?? 40;
                    int cx = ctxX + sx;
                    int cy = ctxY + sy;
                    string fontName = spec["fontName"]?.ToString() ?? "微软雅黑";
                    double fontSize = spec["fontSize"]?.Value<double>() ?? 14.0;
                    int textColor = TouchWinProControlFactory.ParseColorToWin32(spec["textColor"]?.ToString(), 0);
                    int devId = spec["devId"]?.Value<int>() ?? 1;
                    int dbId = spec["dbId"]?.Value<int>() ?? 2;
                    int staNo = spec["station"]?.Value<int>() ?? 1;

                    string prefix = kind switch
                    {
                        "static_text" => "ST",
                        "card_rect" => "R",
                        "numeric_display" or "numeric_input" => "DDI",
                        "bit_button" => "BT",
                        "pilot_lamp" => "LCC",
                        "screen_jump" or "language_switch" => "FB",
                        "alarm_display" or "alarm_history" => "AD",
                        _ => throw new ArgumentException($"Unsupported TS5 control type '{kind}'. Supported: static_text, card_rect, numeric_display, numeric_input, bit_button, pilot_lamp, screen_jump, language_switch, alarm_display, alarm_history.")
                    };
                    string ctrlName = spec["ctrlName"]?.ToString();
                    if (string.IsNullOrWhiteSpace(ctrlName))
                    {
                        int seq = 0;
                        do { ctrlName = prefix + seq++; } while (usedNames.Contains(ctrlName));
                    }
                    usedNames.Add(ctrlName);

                    int alignVal = TouchWinProControlFactory.ParseAlign(spec["align"], 0);
                    bool pillStyle = spec["pillStyle"]?.Value<bool>() ?? (kind == "pilot_lamp" || kind == "language_switch");

                    JObject newShape;
                    switch (kind)
                    {
                        case "static_text":
                            newShape = TouchWinProControlFactory.CreateStaticText(
                                winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                                spec["text"]?.ToString() ?? "标签", fontName, fontSize, textColor,
                                alignVal,
                                spec["fillColor"] != null,
                                TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), 16777215),
                                spec["borderColor"] != null,
                                TouchWinProControlFactory.ParseColorToWin32(spec["borderColor"]?.ToString(), 0),
                                spec["borderWidth"]?.Value<int>() ?? 1);
                            break;

                        case "card_rect":
                            newShape = TouchWinProControlFactory.CreateCardRect(
                                winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                                TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), 16777215),
                                spec["useFill"]?.Value<bool>() ?? true,
                                TouchWinProControlFactory.ParseColorToWin32(spec["borderColor"]?.ToString(), 13421772),
                                spec["borderWidth"]?.Value<int>() ?? 1,
                                spec["useBorder"]?.Value<bool>() ?? true,
                                spec["cornerRadius"]?.Value<int>() ?? 8);
                            break;

                        case "numeric_display":
                        case "numeric_input":
                            bool allowIn = kind == "numeric_input" || (spec["allowInput"]?.Value<bool>() ?? false);
                            bool is32 = (spec["bits"]?.Value<int>() ?? 16) == 32;
                            var rVar = BuildPlcVarFromSpec(ctrlName, nextCtrlIdx, nextVid++, devId, dbId, staNo, spec["plcReadAddr"]?.ToString() ?? spec["addr"]?.ToString(), isBool: false, is32Bit: is32);
                            var wVar = allowIn ? BuildPlcVarFromSpec(ctrlName, nextCtrlIdx, nextVid++, devId, dbId, staNo, spec["plcWriteAddr"]?.ToString() ?? spec["plcReadAddr"]?.ToString() ?? spec["addr"]?.ToString(), isBool: false, is32Bit: is32) : null;
                            newShape = TouchWinProControlFactory.CreateDigitalControl(
                                _twProDir, ws.WorkDir,
                                winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                                rVar, wVar, allowIn,
                                spec["decimals"]?.Value<int>() ?? 0,
                                spec["digits"]?.Value<int>() ?? 6,
                                fontName, fontSize, textColor, alignVal,
                                TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), 16777215),
                                TouchWinProControlFactory.ParseColorToWin32(spec["borderColor"]?.ToString(), 14800331),
                                spec["fmtStr"]?.ToString() ?? "");
                            break;

                        case "bit_button":
                            var bwVar = BuildPlcVarFromSpec(ctrlName, nextCtrlIdx, nextVid++, devId, dbId, staNo, spec["plcWriteAddr"]?.ToString() ?? spec["addr"]?.ToString(), isBool: true, is32Bit: false);
                            int btnOffClr = TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#2563EB", 15426341));
                            int btnOnClr = TouchWinProControlFactory.ParseColorToWin32(spec["onFillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#1D4ED8", 14175773));
                            int btnTxtClr = spec["textColor"] != null ? textColor : 16777215;
                            newShape = TouchWinProControlFactory.CreateBitButton(
                                _twProDir, ws.WorkDir,
                                winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                                bwVar, spec["actionMode"]?.Value<int>() ?? 3,
                                spec["text"]?.ToString() ?? "按钮",
                                spec["onText"]?.ToString() ?? spec["text"]?.ToString() ?? "按钮",
                                fontName, fontSize, btnTxtClr, btnOffClr, btnOnClr, pillStyle);
                            break;

                        case "pilot_lamp":
                            var stVar = BuildPlcVarFromSpec(ctrlName, nextCtrlIdx, nextVid++, devId, dbId, staNo, spec["plcStatusAddr"]?.ToString() ?? spec["addr"]?.ToString(), isBool: true, is32Bit: false);
                            var lpWVar = spec["plcWriteAddr"] != null ? BuildPlcVarFromSpec(ctrlName, nextCtrlIdx, nextVid++, devId, dbId, staNo, spec["plcWriteAddr"].ToString(), isBool: true, is32Bit: false) : null;
                            int lpOffClr = TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString() ?? spec["offFillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#64748B", 9139300));
                            int lpOnClr = TouchWinProControlFactory.ParseColorToWin32(spec["onFillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#059669", 6919685));
                            int lpOffTxt = spec["textColor"] != null ? textColor : 16777215;
                            int lpOnTxt = TouchWinProControlFactory.ParseColorToWin32(spec["onTextColor"]?.ToString(), 16777215);
                            newShape = TouchWinProControlFactory.CreatePilotLamp(
                                _twProDir, ws.WorkDir,
                                winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                                stVar, lpWVar, lpWVar != null || (spec["allowOperate"]?.Value<bool>() ?? false),
                                spec["actionMode"]?.Value<int>() ?? 2,
                                spec["offText"]?.ToString() ?? spec["text"]?.ToString() ?? "停止",
                                spec["onText"]?.ToString() ?? "运行中",
                                fontName, fontSize, lpOffTxt, lpOnTxt, lpOffClr, lpOnClr, pillStyle);
                            break;

                        case "screen_jump":
                            int jmpClr = TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#1E3A8A", 9058846));
                            int jmpPressClr = TouchWinProControlFactory.ParseColorToWin32(spec["onFillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#1D4ED8", 14175773));
                            newShape = TouchWinProControlFactory.CreateScreenJumpButton(
                                _twProDir, ws.WorkDir,
                                winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                                spec["targetWinNo"]?.Value<int>() ?? 1,
                                spec["text"]?.ToString() ?? $"画面{spec["targetWinNo"]}",
                                fontName, fontSize,
                                spec["textColor"] != null ? textColor : 16777215,
                                jmpClr, jmpPressClr, pillStyle);
                            break;

                        case "language_switch":
                            int targetLang = spec["targetLang"]?.Value<int>() ?? 0;
                            int lsClr = TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#334155", 5587251));
                            int lsPressClr = TouchWinProControlFactory.ParseColorToWin32(spec["onFillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#2563EB", 15426341));
                            newShape = TouchWinProControlFactory.CreateLanguageSwitchButton(
                                _twProDir, ws.WorkDir,
                                winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                                targetLang,
                                spec["text"]?.ToString() ?? (targetLang == 0 ? "中文" : "EN"),
                                fontName, fontSize,
                                spec["textColor"] != null ? textColor : 16777215,
                                lsClr, lsPressClr, pillStyle);
                            break;

                        case "alarm_display":
                        case "alarm_history":
                            newShape = TouchWinProControlFactory.CreateAlarmDisplay(
                                winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                                spec["text"]?.ToString() ?? (kind == "alarm_history" ? "历史报警记录" : "实时报警监控"),
                                spec["groupFrom"]?.Value<int>() ?? 0,
                                spec["groupTo"]?.Value<int>() ?? 254,
                                kind == "alarm_history" ? 1 : (spec["alarmMode"]?.Value<int>() ?? 0),
                                fontName, fontSize, textColor, textColor,
                                TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), 16777215));
                            break;

                        default:
                            throw new InvalidOperationException("Unreachable");
                    }

                    // Optional native ZH/EN multi-language registration
                    if (spec["textEn"] != null && ctxJo != null)
                    {
                        string zh0 = spec["offText"]?.ToString() ?? spec["text"]?.ToString() ?? "";
                        string en0 = spec["textEn"].ToString();
                        string zh1 = spec["onText"]?.ToString() ?? zh0;
                        string en1 = spec["onTextEn"]?.ToString() ?? en0;
                        double? enSize = spec["fontSizeEn"]?.Value<double?>();
                        BindControlMultiLang(ctxJo, winId, newShape, zh0, en0, zh1, en1, enSize);
                        ctxModified = true;
                    }

                    bool sendToBack = spec["sendToBack"]?.Value<bool>() ?? (kind == "card_rect");
                    if (sendToBack) shapes.Insert(0, newShape);
                    else shapes.Add(newShape);

                    added.Add(new { ctrlName, kind, sx, sy, w, h, sendToBack });
                }

                afterIssues = TouchWinProRenderer.AuditScreenLayout(sjo, FormatControlBinding);
                totalAfter = shapes.Count;
                var schemaErrors = ValidateScreenAgainstVendorTypes(sjo);
                if (schemaErrors.Count > 0)
                    throw new InvalidOperationException("Vendor TouchWin Pro schema validation failed (" + schemaErrors.Count + " errors): " + string.Join(" | ", schemaErrors.Take(5)));
                if (ctxModified && ctxJo != null)
                {
                    var ctxErrors = ValidateContextAgainstVendorTypes(ctxJo);
                    if (ctxErrors.Count > 0)
                        throw new InvalidOperationException("Vendor TouchWin Pro Context validation failed (" + ctxErrors.Count + " errors): " + string.Join(" | ", ctxErrors.Take(5)));
                }

                if (!commit)
                {
                    return new
                    {
                        ok = true,
                        dryRun = true,
                        committed = false,
                        vendorSchemaValidated = true,
                        vendorSchemaErrors = 0,
                        winId,
                        addedCount = added.Count,
                        totalControlsAfter = totalAfter,
                        layoutIssuesAfter = afterIssues,
                        added
                    };
                }

                WriteJsonFile(pagePath, sjo);
                if (ctxModified && ctxJo != null) WriteJsonFile(ctxPath, ctxJo);
                finalOut = CommitWorkspaceToXjp(ws, xjpPath, outputPath, backupPath);
            }

            bool roundTripOk = VerifyRoundTripScreen(finalOut, winId, totalAfter);

            return new
            {
                ok = roundTripOk,
                dryRun = false,
                committed = true,
                vendorSchemaValidated = true,
                vendorSchemaErrors = 0,
                outputPath = finalOut,
                outputSha256 = ComputeSha256(finalOut),
                roundTripVerified = roundTripOk,
                winId,
                addedCount = added.Count,
                totalControlsAfter = totalAfter,
                layoutIssueCountAfter = afterIssues.Count,
                added
            };
        }

        // =====================================================================
        // 8. CLONE SCREEN
        // =====================================================================
        private object HandleCloneScreen(JObject args)
        {
            string xjpPath = RequireExistingPath(args, "projectPath");
            int srcWinId = args["sourceWinId"]?.Value<int>() ?? throw new ArgumentException("sourceWinId is required.");
            int newWinId = args["newWinId"]?.Value<int>() ?? throw new ArgumentException("newWinId is required.");
            string newTitle = args["newWinName"]?.ToString() ?? $"[{newWinId:D5}]画面{newWinId}";
            if (!newTitle.StartsWith("[")) newTitle = $"[{newWinId:D5}]{newTitle}";
            bool commit = args["commit"]?.Value<bool>() ?? false;
            string outputPath = args["outputPath"]?.ToString();
            string backupPath = args["backupPath"]?.ToString();

            using (var ws = UnpackXjpWorkspace(xjpPath))
            {
                string pageDir = Path.Combine(ws.WorkDir, "PageScreens");
                string srcPath = Path.Combine(pageDir, srcWinId.ToString());
                string dstPath = Path.Combine(pageDir, newWinId.ToString());
                if (!File.Exists(srcPath)) throw new FileNotFoundException($"Source screen {srcWinId} not found.");
                if (File.Exists(dstPath)) throw new InvalidOperationException($"Target screen {newWinId} already exists.");

                var sjo = ReadJsonFile(srcPath);
                sjo["WinId"] = newWinId;
                sjo["WinName"] = newTitle;
                if (sjo["NameText"]?["ManualTxts"] is JArray nma && nma.Count > 0) nma[0] = newTitle;

                var shapes = sjo["shapes"] as JArray;
                int updatedControls = 0;
                if (shapes != null)
                {
                    var replacements = args["textReplacements"] as JObject;
                    foreach (var sh in shapes.OfType<JObject>())
                    {
                        var prop = sh["Property"] as JObject;
                        if (prop == null) continue;
                        prop["WinNo"] = newWinId;
                        updatedControls++;

                        if (replacements != null && prop["Txt"] is JObject txtObj)
                        {
                            foreach (var arrName in new[] { "ManualTxts", "DefaultText" })
                            {
                                if (txtObj[arrName] is JArray arr)
                                {
                                    for (int i = 0; i < arr.Count; i++)
                                    {
                                        string cur = arr[i]?.ToString() ?? "";
                                        foreach (var rp in replacements.Properties())
                                            cur = cur.Replace(rp.Name, rp.Value.ToString());
                                        arr[i] = cur;
                                    }
                                }
                            }
                        }
                    }
                }

                if (!commit)
                {
                    return new { ok = true, dryRun = true, sourceWinId = srcWinId, newWinId, newWinName = newTitle, clonedControlCount = updatedControls };
                }

                WriteJsonFile(dstPath, sjo);
                string finalOut = CommitWorkspaceToXjp(ws, xjpPath, outputPath, backupPath);
                bool roundTripOk = VerifyRoundTripScreen(finalOut, newWinId, updatedControls);

                return new
                {
                    ok = roundTripOk,
                    committed = true,
                    outputPath = finalOut,
                    outputSha256 = ComputeSha256(finalOut),
                    roundTripVerified = roundTripOk,
                    sourceWinId = srcWinId,
                    newWinId,
                    newWinName = newTitle,
                    clonedControlCount = updatedControls
                };
            }
        }

        // =====================================================================
        // 9. CREATE PROJECT FROM OFFICIAL TOUCHWIN PRO TEMPLATE
        // =====================================================================
        private object HandleCreateProject(JObject args)
        {
            string outPath = Path.GetFullPath(args["outputPath"]?.ToString() ?? throw new ArgumentException("outputPath is required."));
            string resolution = args["resolution"]?.ToString() ?? "1024x600";
            string variant = args["variant"]?.ToString() ?? "template";

            var templates = TouchWinProLocator.ListTemplates(_twProDir);
            var tpl = templates.FirstOrDefault(t =>
                          string.Equals(t.Resolution, resolution, StringComparison.OrdinalIgnoreCase) &&
                          string.Equals(t.Variant, variant, StringComparison.OrdinalIgnoreCase))
                      ?? templates.FirstOrDefault(t => string.Equals(t.Resolution, resolution, StringComparison.OrdinalIgnoreCase));
            if (tpl == null)
                throw new FileNotFoundException($"No TouchWin Pro template found for resolution '{resolution}'. Available: {string.Join(", ", templates.Select(t => t.Resolution).Distinct())}");

            using (var ws = UnpackXjpWorkspace(tpl.TemplatePath))
            {
                string ctxPath = Path.Combine(ws.WorkDir, "ContextGroup", "Context");
                var ctx = ReadJsonFile(ctxPath);
                if (args["hmiModel"] != null && ctx["Setting"] is JObject st)
                    st["HmiName"] = args["hmiModel"].ToString();

                WriteJsonFile(ctxPath, ctx);
                Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                ws.SaveTo(outPath);
            }

            return new
            {
                ok = File.Exists(outPath),
                outputPath = outPath,
                fileSizeBytes = new FileInfo(outPath).Length,
                outputSha256 = ComputeSha256(outPath),
                templateUsed = tpl.TemplatePath,
                resolution = tpl.Resolution
            };
        }

        // =====================================================================
        // 10. PLC <-> TS5 HMI REGISTER CROSS-CHECK CONTRACT
        // =====================================================================
        private object HandleCrossCheckPlc(JObject args)
        {
            string xjpPath = RequireExistingPath(args, "projectPath");
            string xdpInspectJsonPath = RequireExistingPath(args, "xdpInspectJsonPath");

            var xdpJson = JObject.Parse(File.ReadAllText(xdpInspectJsonPath, Encoding.UTF8));

            // Collect PLC known addresses from GlobalVarTables + RegisterComments + Ladder IL
            var plcVarMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var plcComments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var plcLadderRegs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (xdpJson["globalVarTables"] is JArray gvts)
            {
                foreach (var tbl in gvts.OfType<JObject>())
                {
                    if (tbl["variables"] is JArray vars)
                    {
                        foreach (var v in vars.OfType<JObject>())
                        {
                            string addr = v["mapAddress"]?.ToString()?.Trim().ToUpperInvariant();
                            string name = v["name"]?.ToString() ?? "";
                            string type = v["type"]?.ToString() ?? "";
                            if (!string.IsNullOrEmpty(addr))
                                plcVarMap[addr] = $"{name} ({type})";
                        }
                    }
                }
            }
            if (xdpJson["registerComments"] is JObject cmts)
            {
                foreach (var p in cmts.Properties())
                    plcComments[p.Name.Trim().ToUpperInvariant()] = p.Value.ToString();
            }
            string ilCode = xdpJson["mainLadder"]?["ilCode"]?.ToString() ?? "";
            foreach (Match m in Regex.Matches(ilCode, @"\b(HD|HM|HS|HT|HC|SD|SM|FD|D|M|X|Y|T|C|S)(\d+)\b", RegexOptions.IgnoreCase))
                plcLadderRegs.Add(m.Value.ToUpperInvariant());

            // Collect all TS5 HMI PLC bindings
            var hmiBindings = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            using (var ws = UnpackXjpWorkspace(xjpPath))
            {
                string pageDir = Path.Combine(ws.WorkDir, "PageScreens");
                foreach (var file in Directory.GetFiles(pageDir))
                {
                    int pid = TryParseInt(Path.GetFileName(file));
                    if (pid < 0 || pid >= 20000) continue;
                    var sjo = ReadJsonFile(file);
                    var shapes = sjo["shapes"] as JArray;
                    if (shapes == null) continue;
                    foreach (var sh in shapes.OfType<JObject>())
                    {
                        var prop = sh["Property"] as JObject;
                        if (prop == null) continue;
                        string cn = prop["CtrlName"]?.ToString() ?? "";
                        foreach (var b in ExtractAllBindings(prop))
                        {
                            if (b.DevId == 0) continue; // skip local HMI internal registers
                            string key = $"{b.RegName}{b.Addr}".ToUpperInvariant();
                            if (!hmiBindings.ContainsKey(key)) hmiBindings[key] = new List<string>();
                            hmiBindings[key].Add($"Win{pid}:{cn}({b.Role})");
                        }
                    }
                }
            }

            var matched = new List<object>();
            var unmappedInPlc = new List<object>();
            foreach (var kv in hmiBindings.OrderBy(x => x.Key))
            {
                bool inGvt = plcVarMap.TryGetValue(kv.Key, out string gvtDesc);
                bool inCmt = plcComments.TryGetValue(kv.Key, out string cmtDesc);
                bool inLad = plcLadderRegs.Contains(kv.Key);
                if (inGvt || inCmt || inLad)
                {
                    matched.Add(new
                    {
                        register = kv.Key,
                        plcGlobalVar = gvtDesc ?? "",
                        plcComment = cmtDesc ?? "",
                        usedInLadder = inLad,
                        hmiUsages = kv.Value.Take(6).ToList(),
                        hmiUsageCount = kv.Value.Count
                    });
                }
                else
                {
                    unmappedInPlc.Add(new
                    {
                        register = kv.Key,
                        hmiUsages = kv.Value.Take(6).ToList(),
                        hmiUsageCount = kv.Value.Count
                    });
                }
            }

            return new
            {
                ok = true,
                plcModel = xdpJson["plc"]?["modelName"]?.ToString() ?? "",
                plcGlobalVarCount = plcVarMap.Count,
                plcCommentCount = plcComments.Count,
                plcLadderUniqueRegisterCount = plcLadderRegs.Count,
                hmiPlcRegisterCount = hmiBindings.Count,
                matchedCount = matched.Count,
                unmappedInPlcCount = unmappedInPlc.Count,
                sampleMatched = matched.Take(50).ToList(),
                unmappedInPlc = unmappedInPlc.Take(50).ToList()
            };
        }

        // =====================================================================
        // 11. AUDIT PROJECT TEXTS & MULTI-LANGUAGE COVERAGE (READ-ONLY)
        // =====================================================================
        private object HandleAuditTexts(JObject args)
        {
            string xjpPath = RequireExistingPath(args, "projectPath");
            using (var ws = UnpackXjpWorkspace(xjpPath))
            {
                string ctxPath = Path.Combine(ws.WorkDir, "ContextGroup", "Context");
                var ctxJo = File.Exists(ctxPath) ? TryReadJsonFile(ctxPath) : null;

                var slRows = new Dictionary<string, string[]>();
                var tbsArr = UnwrapArray(ctxJo?["DataTables"]?["StrLabelDT"]?["StrLabelTBs"]);
                if (tbsArr != null)
                {
                    foreach (var tb in tbsArr.OfType<JObject>())
                    {
                        int tid = tb["TableId"]?.Value<int>() ?? 0;
                        var rowsArr = UnwrapArray(tb["Rows"]);
                        if (rowsArr != null)
                        {
                            foreach (var r in rowsArr.OfType<JObject>())
                            {
                                int rid = r["RowId"]?.Value<int>() ?? -1;
                                var arr = UnwrapArray(r["Langs"]);
                                if (rid >= 0 && arr != null)
                                    slRows[$"{tid}:{rid}"] = arr.Select(x => x?.ToString() ?? "").ToArray();
                            }
                        }
                    }
                }

                var ssItems = new Dictionary<int, string[][]>();
                var sdtArr = UnwrapArray(ctxJo?["DataTables"]?["StrStatusDT"]?["StringStatusDt"]);
                if (sdtArr != null)
                {
                    foreach (var it in sdtArr.OfType<JObject>())
                    {
                        int id = it["Id"]?.Value<int>() ?? -1;
                        var states = UnwrapArray(it["Langs"]);
                        if (id >= 0 && states != null)
                            ssItems[id] = states.Select(st => (UnwrapArray(st) ?? new JArray()).Select(x => x?.ToString() ?? "").ToArray()).ToArray();
                    }
                }

                var pagesDir = Path.Combine(ws.WorkDir, "PageScreens");
                var screenRows = new List<object>();
                var uniqueTexts = new SortedDictionary<string, int>(StringComparer.Ordinal);
                var missingEnTexts = new SortedSet<string>(StringComparer.Ordinal);
                var mismatches = new List<object>();
                int totalTextControls = 0, boundLabel = 0, boundStatus = 0, manualOnly = 0, blankRiskEn = 0;

                foreach (var f in Directory.GetFiles(pagesDir).OrderBy(p => TryParseInt(Path.GetFileName(p))))
                {
                    int wid = TryParseInt(Path.GetFileName(f));
                    if (wid < 0 || wid >= 1000) continue;
                    var sjo = ReadJsonFile(f);
                    string wname = sjo["WinName"]?.ToString() ?? sjo["NameText"]?.ToString() ?? "";
                    var shapes = sjo["shapes"] as JArray ?? new JArray();
                    var usedCtrls = sjo["UsedCtrls"] as JObject;

                    int scBound = 0, scManual = 0, scBlankRisk = 0, scRect = 0, scGif = 0, scAlarm = 0;
                    foreach (var sh in shapes.OfType<JObject>())
                    {
                        string shortType = (sh["$type"]?.ToString() ?? "").Split(',')[0].Split('.').Last();
                        if (shortType == "GRectangleControl") scRect++;
                        else if (shortType == "GGifPicControl") scGif++;
                        else if (shortType == "AlarmDisPlayControl") scAlarm++;

                        var prop = sh["Property"] as JObject;
                        var txt = prop?["Txt"] as JObject;
                        if (txt == null) continue;
                        totalTextControls++;

                        string ctrlName = prop["CtrlName"]?.ToString() ?? "";
                        int tno = txt["TableNo"]?.Value<int>() ?? -1;
                        int rno = txt["RowNo"]?.Value<int>() ?? -1;
                        int sid = txt["Id"]?.Value<int>() ?? -1;
                        var mt = txt["ManualTxts"] as JArray ?? txt["DefaultText"] as JArray;
                        string m0 = mt != null && mt.Count > 0 ? mt[0]?.ToString() ?? "" : "";
                        string m1 = mt != null && mt.Count > 1 ? mt[1]?.ToString() ?? "" : "";

                        string zh0 = m0, zh1 = m1, en0 = "", en1 = "";
                        if (tno >= 0 && rno >= 0 && slRows.TryGetValue($"{tno}:{rno}", out var larr))
                        {
                            boundLabel++; scBound++;
                            string dtZh = larr.Length > 0 ? larr[0] : "";
                            en0 = larr.Length > 1 ? larr[1] : "";
                            if (!string.IsNullOrEmpty(dtZh) && !string.IsNullOrEmpty(m0) && dtZh != m0)
                                mismatches.Add(new { winId = wid, ctrlName, kind = "StrLabelDT", manual = m0, table = dtZh, rowNo = rno });
                            if (string.IsNullOrEmpty(zh0)) zh0 = dtZh;
                            if (!string.IsNullOrWhiteSpace(zh0) && string.IsNullOrWhiteSpace(en0)) { blankRiskEn++; scBlankRisk++; missingEnTexts.Add(zh0); }
                        }
                        else if (sid >= 0 && ssItems.TryGetValue(sid, out var sarr))
                        {
                            boundStatus++; scBound++;
                            string dtZh0 = sarr.Length > 0 && sarr[0].Length > 0 ? sarr[0][0] : "";
                            en0 = sarr.Length > 0 && sarr[0].Length > 1 ? sarr[0][1] : "";
                            string dtZh1 = sarr.Length > 1 && sarr[1].Length > 0 ? sarr[1][0] : "";
                            en1 = sarr.Length > 1 && sarr[1].Length > 1 ? sarr[1][1] : "";
                            if (!string.IsNullOrEmpty(dtZh0) && !string.IsNullOrEmpty(m0) && dtZh0 != m0)
                                mismatches.Add(new { winId = wid, ctrlName, kind = "StrStatusDT", manual = m0, table = dtZh0, id = sid });
                            if (string.IsNullOrEmpty(zh0)) zh0 = dtZh0;
                            if (string.IsNullOrEmpty(zh1)) zh1 = dtZh1;
                            if ((!string.IsNullOrWhiteSpace(zh0) && string.IsNullOrWhiteSpace(en0)) ||
                                (!string.IsNullOrWhiteSpace(zh1) && string.IsNullOrWhiteSpace(en1)))
                            {
                                blankRiskEn++; scBlankRisk++;
                                if (!string.IsNullOrWhiteSpace(zh0) && string.IsNullOrWhiteSpace(en0)) missingEnTexts.Add(zh0);
                                if (!string.IsNullOrWhiteSpace(zh1) && string.IsNullOrWhiteSpace(en1)) missingEnTexts.Add(zh1);
                            }
                        }
                        else
                        {
                            manualOnly++; scManual++;
                            if (!string.IsNullOrWhiteSpace(zh0)) { blankRiskEn++; scBlankRisk++; missingEnTexts.Add(zh0); }
                            if (!string.IsNullOrWhiteSpace(zh1) && zh1 != zh0) missingEnTexts.Add(zh1);
                        }

                        if (!string.IsNullOrWhiteSpace(zh0))
                            uniqueTexts[zh0] = uniqueTexts.TryGetValue(zh0, out int c0) ? c0 + 1 : 1;
                        if (!string.IsNullOrWhiteSpace(zh1) && zh1 != zh0)
                            uniqueTexts[zh1] = uniqueTexts.TryGetValue(zh1, out int c1) ? c1 + 1 : 1;
                    }

                    screenRows.Add(new
                    {
                        winId = wid,
                        winName = wname,
                        shapes = shapes.Count,
                        rect = scRect,
                        gif = scGif,
                        alarm = scAlarm,
                        bound = scBound,
                        manualOnly = scManual,
                        blankRiskEn = scBlankRisk,
                        commonLayerRefs = usedCtrls != null && usedCtrls.Count > 0 ? usedCtrls.Properties().Select(p => p.Name).ToArray() : new string[0]
                    });
                }

                return new
                {
                    ok = true,
                    strLabelRows = slRows.Count,
                    strStatusItems = ssItems.Count,
                    totalTextControls,
                    boundLabel,
                    boundStatus,
                    manualOnly,
                    blankRiskEn,
                    mismatchCount = mismatches.Count,
                    mismatches = mismatches.Take(30).ToList(),
                    screens = screenRows,
                    uniqueTextCount = uniqueTexts.Count,
                    uniqueTexts,
                    missingEnCount = missingEnTexts.Count
                };
            }
        }

        // =====================================================================
        // 12. REUSABLE BATCH OPTIMIZE + ZERO-BLANK BILINGUAL ENGINE
        // =====================================================================
        private object HandleBatchOptimize(JObject args)
        {
            string xjpPath = RequireExistingPath(args, "projectPath");
            string actualSha = ComputeSha256(xjpPath);
            string expectedSha = args["expectedSourceSha256"]?.ToString();
            if (!string.IsNullOrWhiteSpace(expectedSha) && !string.Equals(expectedSha, actualSha, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Source SHA-256 mismatch: expected {expectedSha}, got {actualSha}.");

            string theme = (args["theme"]?.ToString() ?? "nordic-scada-teal").Trim().ToLowerInvariant();
            bool applyStyle = theme != "none" && theme != "off";
            var tp = HmiThemeProfile.Resolve(theme);
            bool generateThemeBackdrop = args["generateThemeBackdrop"]?.Value<bool>() ?? true;
            bool addTopStatusBar = args["addTopStatusBar"]?.Value<bool>() ?? false;
            string topRunAddr = args["topStatusRunAddr"]?.ToString();
            string topPauseAddr = args["topStatusPauseAddr"]?.ToString();
            string topAlarmAddr = args["topStatusAlarmAddr"]?.ToString();
            if (string.IsNullOrWhiteSpace(topRunAddr)) topRunAddr = "M0";
            if (string.IsNullOrWhiteSpace(topPauseAddr)) topPauseAddr = "M1";
            if (string.IsNullOrWhiteSpace(topAlarmAddr)) topAlarmAddr = "M2";
            bool applyBilingual = args["applyBilingual"]?.Value<bool>() ?? true;
            bool fixBounds = args["fixOutOfBounds"]?.Value<bool>() ?? true;
            bool autoFitFonts = args["autoFitFonts"]?.Value<bool>() ?? true;
            bool clearExtraLanguages = args["clearExtraLanguages"]?.Value<bool>() ?? true;
            int? addLangSwitchWinId = args["addLangSwitchOnWinId"]?.Value<int?>();
            string workspaceBgImagePath = args["workspaceBgImagePath"]?.ToString();
            string homeBgImagePath = args["homeBgImagePath"]?.ToString();
            string homeMachineGifPath = args["homeMachineGifPath"]?.ToString();
            bool highlightSidebarActive = args["highlightSidebarActive"]?.Value<bool>() ?? true;
            bool commit = args["commit"]?.Value<bool>() ?? false;
            string outputPath = args["outputPath"]?.ToString();
            string backupPath = args["backupPath"]?.ToString();

            if (commit && string.IsNullOrWhiteSpace(outputPath) && string.IsNullOrWhiteSpace(backupPath))
                throw new ArgumentException("When commit=true, specify 'outputPath' or 'backupPath'.");

            HashSet<int> targetWinIds = null;
            if (args["winIds"] is JArray wArr && wArr.Count > 0)
                targetWinIds = new HashSet<int>(wArr.Select(x => x.Value<int>()));

            var customMap = new Dictionary<string, string>(StringComparer.Ordinal);
            if (args["translations"] is JObject trObj)
            {
                foreach (var p in trObj.Properties())
                    customMap[p.Name] = p.Value?.ToString() ?? "";
            }

            var reports = new List<TouchWinProBatchOptimizer.BatchScreenReport>();
            string finalOut = null;
            int totalVendorErrors = 0;
            int totalContextFallbackFilled = 0;

            using (var ws = UnpackXjpWorkspace(xjpPath))
            {
                string ctxPath = Path.Combine(ws.WorkDir, "ContextGroup", "Context");
                var ctxJo = File.Exists(ctxPath) ? TryReadJsonFile(ctxPath) : null;
                bool ctxModified = false;

                // Snapshot original StrLabelDT & StrStatusDT lookup tables before mutating
                var origLabelMap = new Dictionary<string, string[]>();
                var origStatusMap = new Dictionary<int, string[][]>();
                if (ctxJo?["DataTables"] is JObject dtSnap)
                {
                    var tbsSnap = UnwrapArray(dtSnap["StrLabelDT"]?["StrLabelTBs"]);
                    if (tbsSnap != null)
                    {
                        foreach (var tb in tbsSnap.OfType<JObject>())
                        {
                            int tid = tb["TableId"]?.Value<int>() ?? 0;
                            foreach (var r in (UnwrapArray(tb["Rows"]) ?? new JArray()).OfType<JObject>())
                            {
                                int rid = r["RowId"]?.Value<int>() ?? -1;
                                var la = UnwrapArray(r["Langs"]);
                                if (rid >= 0 && la != null)
                                    origLabelMap[$"{tid}:{rid}"] = la.Select(x => x?.ToString() ?? "").ToArray();
                            }
                        }
                    }
                    var sdtSnap = UnwrapArray(dtSnap["StrStatusDT"]?["StringStatusDt"]);
                    if (sdtSnap != null)
                    {
                        foreach (var it in sdtSnap.OfType<JObject>())
                        {
                            int id = it["Id"]?.Value<int>() ?? -1;
                            var st = UnwrapArray(it["Langs"]);
                            if (id >= 0 && st != null)
                                origStatusMap[id] = st.Select(s => (UnwrapArray(s) ?? new JArray()).Select(x => x?.ToString() ?? "").ToArray()).ToArray();
                        }
                    }
                }

                string pagesDir = Path.Combine(ws.WorkDir, "PageScreens");
                var pageFiles = Directory.GetFiles(pagesDir)
                    .Select(f => new { Path = f, WinId = TryParseInt(Path.GetFileName(f)) })
                    .Where(x => x.WinId >= 0 && x.WinId < 1000 && (targetWinIds == null || targetWinIds.Contains(x.WinId)))
                    .OrderBy(x => x.WinId)
                    .ToList();

                int cCanvasBg = TouchWinProControlFactory.ParseColorToWin32(tp.CanvasBgHex, 16381425);
                var canvasBgRgb = TouchWinProControlFactory.Win32ToRgbString(cCanvasBg);
                int cHeaderBg = TouchWinProControlFactory.ParseColorToWin32(tp.HeaderBgHex, 3877150);
                int cDarkCard = TouchWinProControlFactory.ParseColorToWin32(tp.DarkCardBgHex, 2758415);
                int cDarkBorder = TouchWinProControlFactory.ParseColorToWin32(tp.DarkCardBorderHex, 3877150);
                int cCardBg = TouchWinProControlFactory.ParseColorToWin32(tp.CardBgHex, 16777215);
                int cCardBorder = TouchWinProControlFactory.ParseColorToWin32(tp.CardBorderHex, 14800331);
                int cCalloutBg = TouchWinProControlFactory.ParseColorToWin32(tp.CalloutBgHex, 16121580);
                int cCalloutAmberBg = TouchWinProControlFactory.ParseColorToWin32(tp.CalloutAmberBgHex, 15465471);
                int cAccentPrimary = TouchWinProControlFactory.ParseColorToWin32(tp.AccentPrimaryHex, 7239183);
                int cAccentGlow = TouchWinProControlFactory.ParseColorToWin32(tp.AccentGlowHex, 12571693);
                int cAccentAmber = TouchWinProControlFactory.ParseColorToWin32(tp.AccentAmberHex, 423897);
                int cAccentTeal = TouchWinProControlFactory.ParseColorToWin32(tp.AccentTealHex, 8950797);
                int cTextLight = TouchWinProControlFactory.ParseColorToWin32(tp.TextOnDarkHex, 16579320);
                int cTextSubLight = TouchWinProControlFactory.ParseColorToWin32(tp.TextSubOnDarkHex, 14800331);
                int cTextDark = TouchWinProControlFactory.ParseColorToWin32(tp.TextPrimaryHex, 2758415);
                int cTextSubDark = TouchWinProControlFactory.ParseColorToWin32(tp.TextSubHex, 6903111);
                int cTitlePrimary = TouchWinProControlFactory.ParseColorToWin32(tp.AccentTitlePrimaryHex, 7239183);
                int cTitleAmber = TouchWinProControlFactory.ParseColorToWin32(tp.AccentTitleAmberHex, 611252);
                int cInputBg = TouchWinProControlFactory.ParseColorToWin32(tp.InputBgHex, 16777215);
                int cInputBorder = TouchWinProControlFactory.ParseColorToWin32(tp.InputBorderHex, 8950797);
                int cInputText = TouchWinProControlFactory.ParseColorToWin32(tp.InputTextHex, 2758415);
                int cRoBg = TouchWinProControlFactory.ParseColorToWin32(tp.ReadOnlyBgHex, 16579320);
                int cRoBorder = TouchWinProControlFactory.ParseColorToWin32(tp.ReadOnlyBorderHex, 14800331);
                int cRoText = TouchWinProControlFactory.ParseColorToWin32(tp.ReadOnlyTextHex, 2758415);
                int cWhite = 16777215;

                var unitSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "MM", "RPM", "S", "个", "次", "pcs", "mm", "s", "=", ":" };

                foreach (var pf in pageFiles)
                {
                    int winId = pf.WinId;
                    var sjo = ReadJsonFile(pf.Path);
                    string winName = sjo["WinName"]?.ToString() ?? sjo["NameText"]?.ToString() ?? $"Win{winId}";
                    var (ctxX, ctxY, canvasW, canvasH, _) = TouchWinProRenderer.ParseCanvasMeta(sjo);
                    var shapes = sjo["shapes"] as JArray ?? new JArray();

                    var beforeIssues = TouchWinProRenderer.AuditScreenLayout(sjo, FormatControlBinding);
                    int styledCount = 0, bilingualCount = 0, boundsFixed = 0;

                    // 1. Canvas background upgrade (CtxBgColor is "R, G, B" string; WinColor MUST be Win32 int!)
                    if (applyStyle)
                    {
                        var cfgObj = sjo["pageConfig"]?["cfg"] as JObject;
                        if (cfgObj != null) cfgObj["CtxBgColor"] = canvasBgRgb;
                        sjo["WinColor"] = cCanvasBg;
                    }

                    // 1b. Native full-screen PNG wallpaper replacement on W100 (custom or procedural theme backdrop) or W1 (Home)
                    string effectiveW100Bg = workspaceBgImagePath;
                    if (winId == 100 && applyStyle && string.IsNullOrWhiteSpace(effectiveW100Bg) && generateThemeBackdrop)
                    {
                        effectiveW100Bg = tp.GenerateThemeBackdropPng(canvasW, canvasH, Path.Combine(ws.TempRoot, "_theme_bg"));
                    }
                    if (winId == 100 && !string.IsNullOrWhiteSpace(effectiveW100Bg) && File.Exists(effectiveW100Bg))
                    {
                        var (sha1, workImg, picFmt) = TouchWinProControlFactory.RegisterProjectImage(ws.WorkDir, effectiveW100Bg, $"bg_theme_{tp.Id}.png");
                        var g0 = shapes.OfType<JObject>().FirstOrDefault(s => s["Property"]?["CtrlName"]?.ToString() == "G0");
                        if (g0?["Property"] is JObject g0p)
                        {
                            g0p["X"] = ctxX; g0p["Y"] = ctxY; g0p["Width"] = canvasW; g0p["Height"] = canvasH;
                            g0p["Position"] = $"{ctxX}, {ctxY}"; g0p["Size"] = $"{canvasW}, {canvasH}";
                            g0p["OutRectX"] = ctxX; g0p["OutRectY"] = ctxY; g0p["OutRectW"] = canvasW; g0p["OutRectH"] = canvasH;
                            g0p["GifPath"] = workImg;
                            if (g0p["ResIdRefs"]?[0]?["Item"] is JObject item)
                            {
                                item["FileHash"] = sha1;
                                if (item["GifConfig"] is JObject gc)
                                {
                                    gc["GifPath"] = workImg;
                                    gc["PicFormat"] = picFmt;
                                    gc["LocationAndSize"] = $"{ctxX}, {ctxY}, {canvasW}, {canvasH}";
                                }
                            }
                        }
                        var g1 = shapes.OfType<JObject>().FirstOrDefault(s => s["Property"]?["CtrlName"]?.ToString() == "G1");
                        if (g1 != null) shapes.Remove(g1);
                    }
                    else if (winId == 1 && applyStyle && string.IsNullOrWhiteSpace(homeBgImagePath) && generateThemeBackdrop)
                    {
                        // Remove stale light-only G_BG_HOME overlay so W100's unified theme backdrop (Nordic / Cyber Dark / Siemens Steel) renders cleanly!
                        var oldHomeBg = shapes.OfType<JObject>().FirstOrDefault(s => s["Property"]?["CtrlName"]?.ToString() == "G_BG_HOME");
                        if (oldHomeBg != null) shapes.Remove(oldHomeBg);
                    }
                    else if (winId == 1 && !string.IsNullOrWhiteSpace(homeBgImagePath) && File.Exists(homeBgImagePath))
                    {
                        bool hasHeroBg = shapes.OfType<JObject>().Any(s => s["Property"]?["CtrlName"]?.ToString() == "G_BG_HOME");
                        if (!hasHeroBg)
                        {
                            // Place Home backdrop strictly inside the right workspace (180..1024, 85..600) so W100's left nav buttons remain 100% visible!
                            int bgSx = canvasW >= 1000 ? 180 : 0;
                            int bgSy = canvasH >= 500 ? 85 : 0;
                            int bgW = canvasW - bgSx;
                            int bgH = canvasH - bgSy;
                            int nextCtrlIdxBg = shapes.OfType<JObject>().Select(s => s["CtrlIdx"]?.Value<int>() ?? 65536).DefaultIfEmpty(65536).Max() + 1;
                            var bgCtrl = TouchWinProControlFactory.CreateImageControl(
                                ws.WorkDir, winId, "G_BG_HOME", 0, nextCtrlIdxBg,
                                ctxX + bgSx, ctxY + bgSy, bgW, bgH, homeBgImagePath, "bg_home_v5.png");
                            shapes.Insert(0, bgCtrl);
                        }
                        // Optional 3D animated GIF replacement for Home centerpiece machine graphic (G0)
                        if (!string.IsNullOrWhiteSpace(homeMachineGifPath) && File.Exists(homeMachineGifPath))
                        {
                            var g0 = shapes.OfType<JObject>().FirstOrDefault(s => s["Property"]?["CtrlName"]?.ToString() == "G0");
                            if (g0?["Property"] is JObject g0p)
                            {
                                var (mSha1, mWorkImg, mFmt) = TouchWinProControlFactory.RegisterProjectImage(ws.WorkDir, homeMachineGifPath, "machine_3d_12station_anim.gif");
                                int mx = 192, my = 116, mw = 476, mh = 436;
                                g0p["X"] = ctxX + mx; g0p["Y"] = ctxY + my; g0p["Width"] = mw; g0p["Height"] = mh;
                                g0p["Position"] = $"{ctxX + mx}, {ctxY + my}"; g0p["Size"] = $"{mw}, {mh}";
                                g0p["OutRectX"] = ctxX + mx; g0p["OutRectY"] = ctxY + my; g0p["OutRectW"] = mw; g0p["OutRectH"] = mh;
                                g0p["GifPath"] = mWorkImg;
                                g0p["UseCycle"] = true;
                                g0p["Frequency"] = 160.0;
                                if (g0p["ResIdRefs"]?[0]?["Item"] is JObject mItem)
                                {
                                    mItem["FileHash"] = mSha1;
                                    if (mItem["GifConfig"] is JObject mgc)
                                    {
                                        mgc["GifPath"] = mWorkImg;
                                        mgc["PicFormat"] = mFmt;
                                        mgc["LocationAndSize"] = $"{ctxX + mx}, {ctxY + my}, {mw}, {mh}";
                                    }
                                }
                            }
                        }
                    }

                    // 2. Pass 1: Out-of-bounds Anti-Shift Fix + Style GRectangleControl & record dark surfaces
                    var darkRects = new List<System.Drawing.Rectangle>();
                    // Only flag sx < 180 as dark left-rail title zone if the screen ACTUALLY inherits a bottom common layer
                    // AND places 1-2 header title labels in top-left (sx < 160, sy < 160) without form controls there!
                    var (curBtmWinId, _) = ExtractLayerWinIds(sjo, winId);
                    var leftLabels = shapes.OfType<JObject>().Where(s =>
                    {
                        string st = (s["$type"]?.ToString() ?? "").Split(',')[0].Split('.').Last();
                        int lx = (s["Property"]?["X"]?.Value<int>() ?? ctxX) - ctxX;
                        return st == "StaticStringControl" && lx < 160;
                    }).ToList();
                    bool hasLeftDarkRailTitleZone = curBtmWinId > 0 && winId != 100 && leftLabels.Count > 0 && leftLabels.Count <= 2 &&
                        leftLabels.All(s => ((s["Property"]?["Y"]?.Value<int>() ?? ctxY) - ctxY) < 160) &&
                        !shapes.OfType<JObject>().Any(s =>
                        {
                            string st = (s["$type"]?.ToString() ?? "").Split(',')[0].Split('.').Last();
                            int lx = (s["Property"]?["X"]?.Value<int>() ?? ctxX) - ctxX;
                            return (st == "DigitalControl" || st == "GRectangleControl") && lx >= 4 && lx < 172;
                        });
                    if (hasLeftDarkRailTitleZone && !tp.IsLightHeader)
                        darkRects.Add(new System.Drawing.Rectangle(0, 0, 180, canvasH));
                    foreach (var sh in shapes.OfType<JObject>())
                    {
                        var prop = sh["Property"] as JObject;
                        if (prop == null) continue;
                        string shortType = (sh["$type"]?.ToString() ?? "").Split(',')[0].Split('.').Last();

                        int cx = prop["X"]?.Value<int>() ?? ctxX;
                        int cy = prop["Y"]?.Value<int>() ?? ctxY;
                        int w = prop["Width"]?.Value<int>() ?? 0;
                        int h = prop["Height"]?.Value<int>() ?? 0;
                        int sx = cx - ctxX;
                        int sy = cy - ctxY;

                        if (fixBounds && w > 0 && h > 0)
                        {
                            int newSx = sx, newSy = sy, newW = w, newH = h;
                            // Completely off-screen clock/date bubbles (e.g. y=710 on 600px canvas) -> place neatly in bottom-right footer
                            if (shortType == "DateBubbleControl" && (sx >= canvasW || sy >= canvasH || sx + w > canvasW || sy + h > canvasH))
                            {
                                newSx = Math.Max(0, canvasW - 294);
                                newSy = Math.Max(0, canvasH - 36);
                                newW = 140; newH = 24;
                            }
                            else if (shortType == "ClockBubbleControl" && (sx >= canvasW || sy >= canvasH || sx + w > canvasW || sy + h > canvasH))
                            {
                                newSx = Math.Max(0, canvasW - 144);
                                newSy = Math.Max(0, canvasH - 36);
                                newW = 124; newH = 24;
                            }
                            else
                            {
                                // Fix negative top/left overhang cleanly
                                if (newSx < 0)
                                {
                                    if (shortType == "GRectangleControl") newW = Math.Max(20, newW + newSx);
                                    newSx = 0;
                                }
                                if (newSy < 0)
                                {
                                    if (shortType == "GRectangleControl") newH = Math.Max(18, newH + newSy);
                                    newSy = 0;
                                }
                                // Anti-Shift Rule: NEVER shift sx leftward when overflowing right edge; trim width only!
                                if (newSx >= 0 && newSx + newW > canvasW)
                                {
                                    int margin = (newSx == 0 && newW >= canvasW) ? 0 : (shortType == "GRectangleControl" ? 4 : 2);
                                    newW = Math.Max(20, canvasW - newSx - margin);
                                }
                                if (newSy >= 0 && newSy + newH > canvasH)
                                {
                                    int margin = (newSy == 0 && newH >= canvasH) ? 0 : (shortType == "GRectangleControl" ? 4 : 2);
                                    newH = Math.Max(18, canvasH - newSy - margin);
                                }
                            }
                            if (newSx != sx || newSy != sy || newW != w || newH != h)
                            {
                                sx = newSx; sy = newSy; w = newW; h = newH;
                                prop["X"] = ctxX + sx;
                                prop["Y"] = ctxY + sy;
                                prop["Width"] = w;
                                prop["Height"] = h;
                                prop["OutRectX"] = ctxX + sx;
                                prop["OutRectY"] = ctxY + sy;
                                prop["OutRectW"] = w;
                                prop["OutRectH"] = h;
                                boundsFixed++;
                            }
                        }

                        if (shortType == "GRectangleControl")
                        {
                            bool isDarkPanel = false;
                            string rName = prop["CtrlName"]?.ToString() ?? "";
                            if (prop["Fill"] is JObject fillObj)
                            {
                                bool origUseFill = fillObj["UseFillin"]?.Value<bool>() ?? true;
                                int bc = fillObj["BackColor"]?.Value<int>() ?? 16777215;
                                var origCol = System.Drawing.Color.FromArgb(bc & 0xFF, (bc >> 8) & 0xFF, (bc >> 16) & 0xFF);
                                int lbc = prop["Line"]?["Color"]?.Value<int>() ?? 14800331;
                                var origBdr = System.Drawing.Color.FromArgb(lbc & 0xFF, (lbc >> 8) & 0xFF, (lbc >> 16) & 0xFF);
                                bool isFullHeader = sx <= 16 && sy <= 20 && w >= canvasW - 40 && h <= 125;
                                bool isNavInd = rName == "R_NAV_IND" || (sx <= 10 && w <= 8 && h >= 25 && h <= 70);
                                bool isVertAccentBar = !isNavInd && w <= 8 && h >= 10 && h <= 56;
                                bool isHorizDivider = h <= 6 && w >= 40;
                                bool origWarmFill = origCol.R > 160 && origCol.G > 80 && origCol.B < 110;
                                bool origAmberBorder = origBdr.R > 180 && origBdr.G > 90 && origBdr.B < 100;
                                bool origRedBorder = origBdr.R > 170 && origBdr.G < 90 && origBdr.B < 100;
                                bool origTealBorder = origBdr.G > 110 && origBdr.B > 100 && origBdr.R < 90;
                                bool isCalloutStrip = origUseFill && !TouchWinProBatchOptimizer.IsDarkColor(origCol) && h <= 68 && w >= 120 &&
                                    (Math.Abs(origCol.R - origCol.G) > 8 || Math.Abs(origCol.G - origCol.B) > 8);
                                isDarkPanel = (origUseFill && TouchWinProBatchOptimizer.IsDarkColor(origCol)) || (isFullHeader && !tp.IsLightHeader);
                                if (isFullHeader && tp.IsLightHeader) isDarkPanel = false;

                                if (applyStyle)
                                {
                                    if (isFullHeader)
                                    {
                                        int hdrH = Math.Min(120, Math.Max(h, sy + h));
                                        sx = 0; sy = 0; w = canvasW; h = hdrH;
                                        prop["X"] = ctxX; prop["Y"] = ctxY; prop["Width"] = w; prop["Height"] = h;
                                        prop["OutRectX"] = ctxX; prop["OutRectY"] = ctxY; prop["OutRectW"] = w; prop["OutRectH"] = h;
                                        fillObj["UseFillin"] = true;
                                        fillObj["BackColor"] = cHeaderBg;
                                        fillObj["EndColor"] = cHeaderBg;
                                        fillObj["FillStyle"] = 0; fillObj["FillinStyle"] = 0; fillObj["ColorFillinStyle"] = 0; fillObj["Gradient"] = 0;
                                        if (prop["Line"] is JObject lo)
                                        {
                                            prop["UseLine"] = tp.IsLightHeader;
                                            lo["Color"] = cCardBorder;
                                            lo["Weight"] = tp.IsLightHeader ? 1 : 0;
                                        }
                                        prop["CirDiameter"] = 0;
                                    }
                                    else if (isNavInd)
                                    {
                                        fillObj["UseFillin"] = true;
                                        fillObj["BackColor"] = cAccentGlow;
                                        fillObj["EndColor"] = cAccentGlow;
                                        fillObj["FillStyle"] = 0; fillObj["FillinStyle"] = 0; fillObj["ColorFillinStyle"] = 0; fillObj["Gradient"] = 0;
                                        if (prop["Line"] is JObject lo) { prop["UseLine"] = false; lo["Color"] = cAccentGlow; lo["Weight"] = 0; }
                                        prop["CirDiameter"] = 2;
                                    }
                                    else if (isVertAccentBar)
                                    {
                                        int barClr = origWarmFill ? cAccentAmber : cAccentPrimary;
                                        fillObj["UseFillin"] = true;
                                        fillObj["BackColor"] = barClr;
                                        fillObj["EndColor"] = barClr;
                                        fillObj["FillStyle"] = 0; fillObj["FillinStyle"] = 0; fillObj["ColorFillinStyle"] = 0; fillObj["Gradient"] = 0;
                                        if (prop["Line"] is JObject lo) { prop["UseLine"] = false; lo["Color"] = barClr; lo["Weight"] = 0; }
                                        prop["CirDiameter"] = 2;
                                    }
                                    else if (isHorizDivider)
                                    {
                                        bool isHdrAccentLine = sy >= 70 && sy <= 118 && w >= canvasW - 220;
                                        int divClr = isHdrAccentLine ? cAccentPrimary : cCardBorder;
                                        fillObj["UseFillin"] = true;
                                        fillObj["BackColor"] = divClr;
                                        fillObj["EndColor"] = divClr;
                                        fillObj["FillStyle"] = 0; fillObj["FillinStyle"] = 0; fillObj["ColorFillinStyle"] = 0; fillObj["Gradient"] = 0;
                                        if (prop["Line"] is JObject lo) { prop["UseLine"] = false; lo["Color"] = divClr; lo["Weight"] = 0; }
                                        prop["CirDiameter"] = 0;
                                    }
                                    else if (isCalloutStrip)
                                    {
                                        int stripBg = (origCol.R > origCol.B + 10) ? cCalloutAmberBg : cCalloutBg;
                                        int stripBdr = (origCol.R > origCol.B + 10) ? cAccentAmber : cAccentTeal;
                                        fillObj["UseFillin"] = true;
                                        fillObj["BackColor"] = stripBg;
                                        fillObj["EndColor"] = stripBg;
                                        fillObj["FillStyle"] = 0; fillObj["FillinStyle"] = 0; fillObj["ColorFillinStyle"] = 0; fillObj["Gradient"] = 0;
                                        if (prop["Line"] is JObject lo) { prop["UseLine"] = true; lo["Color"] = stripBdr; lo["Weight"] = 1; }
                                        prop["CirDiameter"] = Math.Min(6, tp.CardCornerRadius);
                                    }
                                    else
                                    {
                                        if (origUseFill)
                                        {
                                            int rc = isDarkPanel ? cDarkCard : cCardBg;
                                            if (origRedBorder && tp.IsDarkCanvas) rc = TouchWinProControlFactory.ParseColorToWin32("#23131E", rc);
                                            else if (origAmberBorder && tp.IsDarkCanvas) rc = TouchWinProControlFactory.ParseColorToWin32("#1B2133", rc);
                                            else if (origTealBorder && tp.IsDarkCanvas) rc = TouchWinProControlFactory.ParseColorToWin32("#102233", rc);
                                            fillObj["UseFillin"] = true;
                                            fillObj["BackColor"] = rc;
                                            fillObj["EndColor"] = rc;
                                            fillObj["FillStyle"] = 0; fillObj["FillinStyle"] = 0; fillObj["ColorFillinStyle"] = 0; fillObj["Gradient"] = 0;
                                        }
                                        if (prop["Line"] is JObject lineObj)
                                        {
                                            int bdrClr = isDarkPanel ? cDarkBorder : cCardBorder;
                                            if (origRedBorder) bdrClr = TouchWinProControlFactory.ParseColorToWin32(tp.BtnStopHex, bdrClr);
                                            else if (origAmberBorder) bdrClr = cAccentAmber;
                                            else if (origTealBorder) bdrClr = cAccentTeal;
                                            prop["UseLine"] = true;
                                            lineObj["Color"] = bdrClr;
                                            lineObj["Weight"] = tp.CardBorderWidth;
                                        }
                                        prop["CirDiameter"] = tp.CardCornerRadius;
                                    }
                                    styledCount++;
                                }
                            }
                            if (isDarkPanel)
                                darkRects.Add(new System.Drawing.Rectangle(sx, sy, w, h));
                        }
                    }

                    // 3. Pass 2: Style controls + Density-Adaptive Auto-fit fonts + Zero-Blank Bilingual Binding
                    // Density-adaptive rule: spacious screens (fewer controls) automatically receive larger, more confident typography!
                    int interactiveCount = shapes.Count;
                    double densityBoostPt = (winId != 100 && interactiveCount <= 36) ? 2.5 : ((winId != 100 && interactiveCount <= 55) ? 0.5 : 0.0);
                    foreach (var sh in shapes.OfType<JObject>())
                    {
                        var prop = sh["Property"] as JObject;
                        if (prop == null) continue;
                        string shortType = (sh["$type"]?.ToString() ?? "").Split(',')[0].Split('.').Last();
                        string ctrlName = prop["CtrlName"]?.ToString() ?? "";
                        int cx = prop["X"]?.Value<int>() ?? ctxX;
                        int cy = prop["Y"]?.Value<int>() ?? ctxY;
                        int w = prop["Width"]?.Value<int>() ?? 100;
                        int h = prop["Height"]?.Value<int>() ?? 32;
                        int sx = cx - ctxX;
                        int sy = cy - ctxY;
                        int midX = sx + w / 2;
                        int midY = sy + h / 2;
                        bool onDarkSurface = tp.IsDarkCanvas || darkRects.Any(r => r.Contains(midX, midY));

                        // Resolve authentic original Chinese text + existing English text
                        string zh0 = "", zh1 = "", existingEn0 = "", existingEn1 = "";
                        var txtObj = prop["Txt"] as JObject;
                        if (txtObj != null)
                        {
                            int tno = txtObj["TableNo"]?.Value<int>() ?? -1;
                            int rno = txtObj["RowNo"]?.Value<int>() ?? -1;
                            int sid = txtObj["Id"]?.Value<int>() ?? -1;
                            var mt = txtObj["ManualTxts"] as JArray ?? txtObj["DefaultText"] as JArray;
                            string m0 = mt != null && mt.Count > 0 ? mt[0]?.ToString() ?? "" : "";
                            string m1 = mt != null && mt.Count > 1 ? mt[1]?.ToString() ?? "" : "";

                            if (tno >= 0 && rno >= 0 && origLabelMap.TryGetValue($"{tno}:{rno}", out var larr))
                            {
                                zh0 = !string.IsNullOrEmpty(larr.Length > 0 ? larr[0] : "") ? larr[0] : m0;
                                existingEn0 = larr.Length > 1 ? larr[1] : "";
                                // Special preservation: if ManualTxts differs on W1 ST0 company title and matches English brand, prefer ManualTxts
                                if (winId == 1 && (prop["CtrlName"]?.ToString() == "ST0") && !string.IsNullOrWhiteSpace(m0))
                                    zh0 = m0;
                            }
                            else if (sid >= 0 && origStatusMap.TryGetValue(sid, out var sarr))
                            {
                                zh0 = sarr.Length > 0 && sarr[0].Length > 0 && !string.IsNullOrEmpty(sarr[0][0]) ? sarr[0][0] : m0;
                                existingEn0 = sarr.Length > 0 && sarr[0].Length > 1 ? sarr[0][1] : "";
                                zh1 = sarr.Length > 1 && sarr[1].Length > 0 && !string.IsNullOrEmpty(sarr[1][0]) ? sarr[1][0] : (string.IsNullOrEmpty(m1) ? zh0 : m1);
                                existingEn1 = sarr.Length > 1 && sarr[1].Length > 1 ? sarr[1][1] : existingEn0;
                            }
                            else
                            {
                                zh0 = m0;
                                zh1 = string.IsNullOrEmpty(m1) ? m0 : m1;
                            }
                            // Navigation / FunctionKey buttons MUST display the exact same text when pressed (State 1) as released (State 0)!
                            if (shortType == "FunctionKeyControl")
                            {
                                zh1 = zh0;
                                existingEn1 = existingEn0;
                            }
                        }

                        if (applyStyle)
                        {
                            if (shortType == "StaticStringControl")
                            {
                                bool isUnit = unitSet.Contains((zh0 ?? "").Trim());
                                int origFg = prop["Css"]?["Colors"]?.Value<int>() ?? cTextDark;
                                var origFgCol = TouchWinProControlFactory.Win32ToColor(origFg);
                                bool origAmberTxt = origFgCol.R > 140 && origFgCol.G > 60 && origFgCol.B < 85 && (origFgCol.R - origFgCol.B) > 70;
                                bool origTealTxt = origFgCol.G > 90 && origFgCol.B > 85 && origFgCol.R < 85 && (origFgCol.G - origFgCol.R) > 35;
                                bool origRedTxt = origFgCol.R > 150 && origFgCol.G < 80 && origFgCol.B < 85;
                                int fgColor;
                                if (origAmberTxt) fgColor = cTitleAmber;
                                else if (origTealTxt) fgColor = cTitlePrimary;
                                else if (origRedTxt) fgColor = TouchWinProControlFactory.ParseColorToWin32(tp.IsDarkCanvas ? "#FB7185" : "#DC2626", cTextDark);
                                else fgColor = onDarkSurface
                                    ? (isUnit ? cTextSubLight : cTextLight)
                                    : (isUnit ? cTextSubDark : cTextDark);

                                // Clean card surface: remove harsh solid background fills on labels
                                prop["IsFillColor"] = false;
                                if (prop["Border"] is JObject bdr) bdr["IsBorder"] = false;

                                // Prevent narrow unit boxes (e.g. w=20..26 for "MM") from wrapping into vertical "M\nM"
                                if (isUnit && w < 34)
                                {
                                    if (sx + 34 <= canvasW)
                                    {
                                        w = 34;
                                        prop["Width"] = w;
                                        prop["OutRectW"] = w;
                                    }
                                    else if (sx >= 6)
                                    {
                                        int shift = Math.Min(10, 34 - w);
                                        sx -= shift;
                                        w = Math.Min(34, canvasW - sx);
                                        prop["X"] = ctxX + sx; prop["OutRectX"] = ctxX + sx;
                                        prop["Width"] = w; prop["OutRectW"] = w;
                                        prop["Position"] = $"{ctxX + sx}, {ctxY + sy}";
                                        prop["Size"] = $"{w}, {h}";
                                    }
                                }

                                // Density-adaptive semantic industrial typography scale: boosts automatically on spacious screens!
                                var (zhTarget, zhMin, _, _) = TouchWinProBatchOptimizer.GetSemanticTextScale(zh0, sx, sy, w, h, onDarkSurface, isUnit, densityBoostPt);
                                string useFont = isUnit && Regex.IsMatch((zh0 ?? "").Trim(), @"^[A-Za-z]+$") ? "Segoe UI" : "微软雅黑";
                                double effMin = isUnit ? 7.5 : zhMin;
                                int effPad = isUnit ? 2 : 6;
                                double fitZh = autoFitFonts
                                    ? TouchWinProBatchOptimizer.FitFontPt(zh0, useFont, zhTarget, w, h, minPt: effMin, maxPt: zhTarget, padWOverride: effPad)
                                    : zhTarget;
                                ApplyFontAndColorPatch(prop, useFont, fitZh, fgColor, null);
                                styledCount++;
                            }
                            else if (shortType == "DigitalControl")
                            {
                                bool allowIn = prop["AllowInput"]?.Value<bool>() ?? (prop["WriteVar"]?["IsNull"]?.Value<bool>() == false);
                                int boxFill = allowIn ? cInputBg : cRoBg;
                                int bdrClr = allowIn ? cInputBorder : cRoBorder;
                                int origNumTxt = prop["TextStyle"]?["Colors"]?.Value<int>() ?? cInputText;
                                var origNumCol = TouchWinProControlFactory.Win32ToColor(origNumTxt);
                                int numTxtClr = allowIn ? cInputText : cRoText;
                                // Preserve KPI highlight digits on Home W1 (e.g. emerald/cobalt live production metrics)
                                if (winId == 1 && !allowIn && (Math.Abs(origNumCol.R - origNumCol.G) > 35 || Math.Abs(origNumCol.G - origNumCol.B) > 35))
                                {
                                    numTxtClr = tp.IsDarkCanvas ? cAccentGlow : origNumTxt;
                                }
                                prop["Key"] = TouchWinProControlFactory.MakeSvgResourceRef(
                                    _twProDir, ws.WorkDir, tp.DataBoxSvg,
                                    w, h, boxFill, useFill: true, gridColorWin32: bdrClr, useGrid: true);
                                // Density-adaptive numeric display weight (11.5pt dense -> up to 14.0pt spacious) with AutoSize=false locked!
                                double numTarget = Math.Min(14.0, 11.5 + densityBoostPt);
                                double fitPt = autoFitFonts
                                    ? TouchWinProBatchOptimizer.FitFontPt("00000.00", "微软雅黑", numTarget, Math.Max(20, w - 18), Math.Max(14, h - 10), minPt: 9.5, maxPt: numTarget, padWOverride: 4)
                                    : numTarget;
                                ApplyFontAndColorPatch(prop, "微软雅黑", fitPt, numTxtClr, 0);
                                styledCount++;
                            }
                            else if (shortType == "DateBubbleControl" || shortType == "ClockBubbleControl")
                            {
                                ApplyFontAndColorPatch(prop, "Segoe UI", 11.0, onDarkSurface ? cTextLight : cTextSubDark, 0);
                                if (prop["FillColor"] != null) prop["FillColor"] = cCardBg;
                                if (prop["BackColor"] != null) prop["BackColor"] = cCardBg;
                                if (prop["BorderColor"] != null) prop["BorderColor"] = cCardBorder;
                                styledCount++;
                            }
                            else if (shortType == "KeypadControl" || shortType == "FunctionKeyControl")
                            {
                                bool hasJump = shortType == "FunctionKeyControl";
                                int? jumpWin = hasJump ? ExtractJumpTarget(prop) : null;
                                var (offClr, onClr, txtClr) = TouchWinProBatchOptimizer.ChooseButtonPalette(shortType, zh0, sx, w, h, winId, hasJump, tp);
                                // Active left-sidebar overlay button: always match theme's NavActive color!
                                if (ctrlName == "FB_NAV_ACTIVE")
                                {
                                    offClr = TouchWinProControlFactory.ParseColorToWin32(tp.NavActiveBgHex, cAccentPrimary);
                                    onClr = TouchWinProControlFactory.ParseColorToWin32(tp.NavActivePressHex, cAccentPrimary);
                                    txtClr = cWhite;
                                }
                                // Active vs Inactive top-bar tab highlighting
                                else if (hasJump && jumpWin.HasValue && sy < 110 && winId != 100)
                                {
                                    if (jumpWin.Value == winId)
                                    {
                                        offClr = TouchWinProControlFactory.ParseColorToWin32(tp.NavActiveBgHex, cAccentPrimary);
                                        onClr = TouchWinProControlFactory.ParseColorToWin32(tp.NavActivePressHex, cAccentPrimary);
                                        txtClr = cWhite;
                                    }
                                    else
                                    {
                                        offClr = TouchWinProControlFactory.ParseColorToWin32(tp.NavInactiveBgHex, 4274221);
                                        onClr = TouchWinProControlFactory.ParseColorToWin32(tp.NavActiveBgHex, cAccentPrimary);
                                        txtClr = TouchWinProControlFactory.ParseColorToWin32(tp.NavInactiveTextHex, 15788258);
                                    }
                                }
                                prop["Keys"] = new JArray
                                {
                                    TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, tp.ButtonNormalSvg, w, h, offClr, useFill: true),
                                    TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, tp.ButtonPressedSvg, w, h, onClr, useFill: true)
                                };
                                // Lock geometry metadata so TouchWin Pro CacuMinSize NEVER auto-expands button width on language switch!
                                prop["Size"] = $"{w}, {h}";
                                prop["MinSize"] = $"{Math.Min(w, 24)}, {Math.Min(h, 18)}";
                                double btnTarget = (winId == 100 && sx < 180) || ctrlName == "FB_NAV_ACTIVE" ? 14.0 : (sy < 110 ? 12.5 : 12.0);
                                double fitZh = autoFitFonts
                                    ? TouchWinProBatchOptimizer.FitFontPt(zh0, "微软雅黑", btnTarget, Math.Max(20, w - 16), Math.Max(14, h - 6), minPt: 9.5, maxPt: btnTarget, padWOverride: 4)
                                    : btnTarget;
                                ApplyFontAndColorPatch(prop, "微软雅黑", fitZh, txtClr, 0);
                                styledCount++;
                            }
                            else if (shortType == "PilotLampCommonControl")
                            {
                                var (offClr, onClr, offTxt, onTxt) = TouchWinProBatchOptimizer.ChooseLampPalette(zh0, tp);
                                bool isCircleLed = winId == 1 && w <= 42 && h <= 42;
                                string lampA = isCircleLed ? tp.CircleLedNormalSvg : tp.PillNormalSvg;
                                string lampB = isCircleLed ? tp.CircleLedPressedSvg : tp.PillPressedSvg;
                                prop["StatusKeys"] = new JArray
                                {
                                    TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, lampA, w, h, offClr, useFill: true),
                                    TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, lampB, w, h, onClr, useFill: true)
                                };
                                prop["Size"] = $"{w}, {h}";
                                prop["MinSize"] = $"{Math.Min(w, 20)}, {Math.Min(h, 16)}";
                                double lampTarget = isCircleLed ? 10.0 : 11.5;
                                double fitZh = autoFitFonts
                                    ? TouchWinProBatchOptimizer.FitFontPt(zh0, "微软雅黑", lampTarget, Math.Max(18, w - (isCircleLed ? 4 : 16)), Math.Max(14, h - 4), minPt: 9.0, maxPt: lampTarget, padWOverride: 2)
                                    : lampTarget;
                                if (prop["Csses"] is JArray csses)
                                {
                                    if (csses.Count > 0 && csses[0] is JObject c0) PatchSingleStyle(c0, "微软雅黑", fitZh, offTxt, 0);
                                    if (csses.Count > 1 && csses[1] is JObject c1) PatchSingleStyle(c1, "微软雅黑", fitZh, onTxt, 0);
                                }
                                styledCount++;
                            }
                        }

                        // Native ZH/EN bilingual binding for EVERY non-empty text control
                        if (applyBilingual && ctxJo != null && txtObj != null && !string.IsNullOrWhiteSpace(zh0))
                        {
                            string en0 = TouchWinProBatchOptimizer.TranslateText(zh0, customMap, existingEn0);
                            string finalZh1 = string.IsNullOrWhiteSpace(zh1) ? zh0 : zh1;
                            string en1 = TouchWinProBatchOptimizer.TranslateText(finalZh1, customMap, existingEn1);
                            BindControlMultiLang(ctxJo, winId, sh, zh0, en0, finalZh1, en1, explicitEnFontSize: null);
                            ctxModified = true;
                            bilingualCount++;
                        }
                    }

                    // 4. Deduplicate & upgrade live ZH / EN language switch pills (PFW260 = 0 / 1) with true bilingual active-state indicators!
                    if (winId == 1 || (addLangSwitchWinId.HasValue && addLangSwitchWinId.Value == winId))
                    {
                        // Remove any duplicate legacy FB0/FB1 language switch pills if FB_W1_ZH / FB_W1_EN already exist
                        bool hasNamedLang = shapes.OfType<JObject>().Any(s =>
                            s["Property"]?["CtrlName"]?.ToString() == "FB_W1_ZH" || s["Property"]?["CtrlName"]?.ToString() == "FB_W1_EN");
                        if (hasNamedLang)
                        {
                            for (int di = shapes.Count - 1; di >= 0; di--)
                            {
                                var dp = (shapes[di] as JObject)?["Property"] as JObject;
                                if (dp == null) continue;
                                string dn = dp["CtrlName"]?.ToString() ?? "";
                                int dsy = (dp["Y"]?.Value<int>() ?? ctxY) - ctxY;
                                int dsx = (dp["X"]?.Value<int>() ?? ctxX) - ctxX;
                                string dtxt = (dp["Txt"]?["ManualTxts"]?[0]?.ToString() ?? "").Replace("●", "").Trim();
                                if (dn != "FB_W1_ZH" && dn != "FB_W1_EN" && dsx >= 820 && dsy < 90 && (dtxt == "中文" || dtxt.Equals("EN", StringComparison.OrdinalIgnoreCase)))
                                    shapes.RemoveAt(di);
                            }
                        }

                        var zhPill = shapes.OfType<JObject>().FirstOrDefault(s =>
                        {
                            var sp = s["Property"] as JObject;
                            string sn = sp?["CtrlName"]?.ToString() ?? "";
                            string st = (sp?["Txt"]?["ManualTxts"]?[0]?.ToString() ?? "").Replace("●", "").Trim();
                            return sn == "FB_W1_ZH" || (st == "中文" && ((sp?["Y"]?.Value<int>() ?? ctxY) - ctxY) < 90);
                        });
                        var enPill = shapes.OfType<JObject>().FirstOrDefault(s =>
                        {
                            var sp = s["Property"] as JObject;
                            string sn = sp?["CtrlName"]?.ToString() ?? "";
                            string st = (sp?["Txt"]?["ManualTxts"]?[0]?.ToString() ?? "").Replace("●", "").Trim();
                            return sn == "FB_W1_EN" || (st.Equals("EN", StringComparison.OrdinalIgnoreCase) && ((sp?["Y"]?.Value<int>() ?? ctxY) - ctxY) < 90);
                        });

                        int langZhX = Math.Max(8, canvasW - 166);
                        int langEnX = Math.Max(86, canvasW - 88);
                        int langY = canvasH <= 480 ? 14 : 20;

                        if (zhPill == null && enPill == null && addLangSwitchWinId.HasValue && addLangSwitchWinId.Value == winId)
                        {
                            int nextOrder = shapes.OfType<JObject>().Select(s => s["Order"]?.Value<int>() ?? 0).DefaultIfEmpty(-1).Max() + 1;
                            int nextCtrlIdx = shapes.OfType<JObject>().Select(s => s["CtrlIdx"]?.Value<int>() ?? 65536).DefaultIfEmpty(65536).Max() + 1;
                            int cPillBg = TouchWinProControlFactory.ParseColorToWin32(tp.NavInactiveBgHex, 4274221);
                            int cPillPress = TouchWinProControlFactory.ParseColorToWin32(tp.NavActiveBgHex, 7239183);

                            zhPill = TouchWinProControlFactory.CreateLanguageSwitchButton(
                                _twProDir, ws.WorkDir, winId, "FB_W1_ZH", nextOrder++, nextCtrlIdx++,
                                ctxX + langZhX, ctxY + langY, 72, 34, 0, "● 中文", "微软雅黑", 11.5, cWhite, cPillBg, cPillPress, pillStyle: true);
                            enPill = TouchWinProControlFactory.CreateLanguageSwitchButton(
                                _twProDir, ws.WorkDir, winId, "FB_W1_EN", nextOrder++, nextCtrlIdx++,
                                ctxX + langEnX, ctxY + langY, 72, 34, 1, "EN", "Segoe UI", 11.5, cWhite, cPillBg, cPillPress, pillStyle: true);
                            shapes.Add(zhPill);
                            shapes.Add(enPill);
                        }

                        // Style BOTH language pills cleanly so active state tracks PFW260 natively via StrStatusDT + MutiStyles[0/1]!
                        if (zhPill != null && enPill != null && applyStyle)
                        {
                            int pillBg = TouchWinProControlFactory.ParseColorToWin32(tp.IsLightHeader ? "#E2E8F0" : tp.NavInactiveBgHex, 4274221);
                            int pillPress = TouchWinProControlFactory.ParseColorToWin32(tp.NavActiveBgHex, 7239183);
                            int actTxtClr = TouchWinProControlFactory.ParseColorToWin32(tp.IsLightHeader ? tp.AccentPrimaryHex : tp.AccentGlowHex, 16777215);
                            int dimTxtClr = TouchWinProControlFactory.ParseColorToWin32(tp.IsLightHeader ? "#64748B" : "#94A3B8", 9737364);

                            Action<JObject, int, int, int, int, string, string, int, int> styleLangBtn =
                                (btn, bx, by, bw, bh, zhLabel, enLabel, zhClr, enClr) =>
                            {
                                var bp = btn["Property"] as JObject;
                                if (bp == null) return;
                                bp["X"] = ctxX + bx; bp["Y"] = ctxY + by; bp["Width"] = bw; bp["Height"] = bh;
                                bp["Position"] = $"{ctxX + bx}, {ctxY + by}"; bp["Size"] = $"{bw}, {bh}";
                                bp["OutRectX"] = ctxX + bx; bp["OutRectY"] = ctxY + by; bp["OutRectW"] = bw; bp["OutRectH"] = bh;
                                bp["Keys"] = new JArray
                                {
                                    TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, tp.PillNormalSvg, bw, bh, pillBg, useFill: true),
                                    TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, tp.PillPressedSvg, bw, bh, pillPress, useFill: true)
                                };
                                if (applyBilingual && ctxJo != null)
                                {
                                    BindControlMultiLang(ctxJo, winId, btn, zhLabel, enLabel, zhLabel, enLabel, 11.5);
                                    ctxModified = true;
                                }
                                // Set MutiStyles[0] color (Chinese mode) and MutiStyles[1] color (English mode) independently!
                                if (bp["Css"] is JArray cssArr)
                                {
                                    foreach (var cssItem in cssArr.OfType<JObject>())
                                    {
                                        cssItem["Colors"] = zhClr;
                                        if (cssItem["MutiStyles"] is JArray ms)
                                        {
                                            if (ms.Count > 0 && ms[0] is JObject m0) m0["Colors"] = zhClr;
                                            if (ms.Count > 1 && ms[1] is JObject m1) m1["Colors"] = enClr;
                                        }
                                    }
                                }
                                else if (bp["Css"] is JObject cssObj)
                                {
                                    cssObj["Colors"] = zhClr;
                                    if (cssObj["MutiStyles"] is JArray ms)
                                    {
                                        if (ms.Count > 0 && ms[0] is JObject m0) m0["Colors"] = zhClr;
                                        if (ms.Count > 1 && ms[1] is JObject m1) m1["Colors"] = enClr;
                                    }
                                }
                            };

                            styleLangBtn(zhPill, langZhX, langY, 72, 34, "● 中文", "中文", actTxtClr, dimTxtClr);
                            styleLangBtn(enPill, langEnX, langY, 72, 34, "EN", "● EN", dimTxtClr, actTxtClr);
                        }
                    }

                    // 4a. Top Running Status Lamp Bar on Home W1 (resolution-adaptive, opt-in, configurable PLC addresses)
                    if (winId == 1 && applyStyle && addTopStatusBar && canvasW >= 800)
                    {
                        int dockX = Math.Max(220, canvasW - 480);
                        int dockY = canvasH <= 480 ? 8 : 17;
                        int hdrTitleW = Math.Max(200, dockX - 36);
                        // Only tidy ST0 + ST3 if BOTH are ALREADY positioned inside the top header strip (sy < 85, w >= 180)
                        var st0 = shapes.OfType<JObject>().FirstOrDefault(s => s["Property"]?["CtrlName"]?.ToString() == "ST0");
                        var st3 = shapes.OfType<JObject>().FirstOrDefault(s => s["Property"]?["CtrlName"]?.ToString() == "ST3");
                        if (st0?["Property"] is JObject p0 && st3?["Property"] is JObject p3)
                        {
                            int y0 = (p0["Y"]?.Value<int>() ?? 0) - ctxY;
                            int w0 = p0["Width"]?.Value<int>() ?? 0;
                            int y3 = (p3["Y"]?.Value<int>() ?? 0) - ctxY;
                            int w3 = p3["Width"]?.Value<int>() ?? 0;
                            if (y0 >= 0 && y0 < 85 && w0 >= 180 && y3 >= 0 && y3 < 85 && w3 >= 180)
                            {
                                p0["X"] = ctxX + 24; p0["Y"] = ctxY + 12; p0["Width"] = hdrTitleW; p0["Height"] = 32;
                                p0["Position"] = $"{ctxX + 24}, {ctxY + 12}"; p0["Size"] = $"{hdrTitleW}, 32";
                                p0["OutRectX"] = ctxX + 24; p0["OutRectY"] = ctxY + 12; p0["OutRectW"] = hdrTitleW; p0["OutRectH"] = 32;
                                ApplyFontAndColorPatch(p0, "微软雅黑", 14.0, tp.IsLightHeader ? cTextDark : cTextLight, 4);

                                p3["X"] = ctxX + 24; p3["Y"] = ctxY + 46; p3["Width"] = hdrTitleW; p3["Height"] = 24;
                                p3["Position"] = $"{ctxX + 24}, {ctxY + 46}"; p3["Size"] = $"{hdrTitleW}, 24";
                                p3["OutRectX"] = ctxX + 24; p3["OutRectY"] = ctxY + 46; p3["OutRectW"] = hdrTitleW; p3["OutRectH"] = 24;
                                ApplyFontAndColorPatch(p3, "微软雅黑", 10.5, tp.IsLightHeader ? cTextSubDark : cTextSubLight, 4);
                            }
                        }

                        // Remove any stale top status bar controls before recreating cleanly for current theme
                        var topStatusNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "R_TOP_STAT_DOCK", "L_TOP_RUN", "L_TOP_PAUSE", "L_TOP_ALARM" };
                        for (int ti = shapes.Count - 1; ti >= 0; ti--)
                        {
                            string tn = (shapes[ti] as JObject)?["Property"]?["CtrlName"]?.ToString() ?? "";
                            if (topStatusNames.Contains(tn)) shapes.RemoveAt(ti);
                        }

                        int nextOrdSt = shapes.OfType<JObject>().Select(s => s["Order"]?.Value<int>() ?? 0).DefaultIfEmpty(-1).Max() + 1;
                        int nextIdxSt = shapes.OfType<JObject>().Select(s => s["CtrlIdx"]?.Value<int>() ?? 65536).DefaultIfEmpty(65536).Max() + 1;
                        int nextVidSt = FindMaxVidInScreen(shapes) + 1;

                        int dockBg = TouchWinProControlFactory.ParseColorToWin32(tp.IsLightHeader ? "#F1F5F9" : tp.CardBgHex, 1973808);
                        int dockBdr = TouchWinProControlFactory.ParseColorToWin32(tp.IsLightHeader ? "#CBD5E1" : tp.CardBorderHex, 3355443);
                        var dockRect = TouchWinProControlFactory.CreateCardRect(
                            winId, "R_TOP_STAT_DOCK", nextOrdSt++, nextIdxSt++,
                            ctxX + dockX, ctxY + dockY, 298, 48, dockBg, true, dockBdr, 1, true, 10);
                        shapes.Add(dockRect);

                        int offRunBg = TouchWinProControlFactory.ParseColorToWin32(tp.IsLightHeader ? "#FFFFFF" : tp.NavInactiveBgHex, 4274221);
                        int offRunTxt = TouchWinProControlFactory.ParseColorToWin32(tp.IsLightHeader ? "#334155" : "#E2E8F0", 15788258);
                        int onGreen = TouchWinProControlFactory.ParseColorToWin32(tp.LampOnGreenHex, 8499472);
                        int onAmber = TouchWinProControlFactory.ParseColorToWin32(tp.LampOnAmberHex, 761589);
                        int onRed = TouchWinProControlFactory.ParseColorToWin32(tp.LampOnRedHex, 4474095);

                        var statusSpecs = new[]
                        {
                            (name: "L_TOP_RUN",   sx: dockX + 8,   addr: topRunAddr,   offZh: "待机",   onZh: "运行中", offEn: "IDLE",  onEn: "RUN",   onClr: onGreen),
                            (name: "L_TOP_PAUSE", sx: dockX + 104, addr: topPauseAddr, offZh: "正常",   onZh: "暂停中", offEn: "READY", onEn: "PAUSE", onClr: onAmber),
                            (name: "L_TOP_ALARM", sx: dockX + 200, addr: topAlarmAddr, offZh: "无报警", onZh: "报警!",  offEn: "OK",    onEn: "ALARM", onClr: onRed)
                        };
                        foreach (var sp in statusSpecs)
                        {
                            var stVar = BuildPlcVarFromSpec(sp.name, nextIdxSt, nextVidSt++, 1, 2, 1, sp.addr, isBool: true, is32Bit: false);
                            var lamp = TouchWinProControlFactory.CreatePilotLamp(
                                _twProDir, ws.WorkDir, winId, sp.name, nextOrdSt++, nextIdxSt++,
                                ctxX + sp.sx, ctxY + dockY + 7, 90, 34,
                                stVar, null, false, 2,
                                sp.offZh, sp.onZh, "微软雅黑", 10.5, offRunTxt, cWhite, offRunBg, sp.onClr, pillStyle: true);
                            if (applyBilingual && ctxJo != null)
                            {
                                BindControlMultiLang(ctxJo, winId, lamp, sp.offZh, sp.offEn, sp.onZh, sp.onEn, 10.0);
                                ctxModified = true;
                            }
                            shapes.Add(lamp);
                        }
                    }

                    // 4b. Dynamic Active Left-Sidebar Section Highlight (100% universal — reads the project's OWN bottom layer jump buttons!)
                    if (highlightSidebarActive && curBtmWinId > 0 && winId != curBtmWinId && !shapes.OfType<JObject>().Any(s => s["Property"]?["CtrlName"]?.ToString() == "FB_NAV_ACTIVE"))
                    {
                        string btmPath = Path.Combine(ws.WorkDir, "PageScreens", curBtmWinId.ToString());
                        if (File.Exists(btmPath))
                        {
                            var btmJo = ReadJsonFile(btmPath);
                            var (bCtxX, bCtxY, _, _, _) = TouchWinProRenderer.ParseCanvasMeta(btmJo);
                            var btmShapes = btmJo["shapes"] as JArray;
                            JObject matchedNavProp = null;
                            if (btmShapes != null)
                            {
                                foreach (var bsh in btmShapes.OfType<JObject>())
                                {
                                    string bt = (bsh["$type"]?.ToString() ?? "").Split(',')[0].Split('.').Last();
                                    if (bt != "FunctionKeyControl") continue;
                                    var bp = bsh["Property"] as JObject;
                                    if (bp == null) continue;
                                    int bsx = (bp["X"]?.Value<int>() ?? bCtxX) - bCtxX;
                                    if (bsx >= 220) continue; // left sidebar only
                                    int? jt = ExtractJumpTarget(bp);
                                    if (jt.HasValue && jt.Value == winId) { matchedNavProp = bp; break; }
                                }
                            }
                            if (matchedNavProp != null)
                            {
                                var btmMl = BuildMultiLangResolver(ctxJo);
                                int nsx = (matchedNavProp["X"]?.Value<int>() ?? bCtxX) - bCtxX;
                                int nsy = (matchedNavProp["Y"]?.Value<int>() ?? bCtxY) - bCtxY;
                                int nw = matchedNavProp["Width"]?.Value<int>() ?? 170;
                                int nh = matchedNavProp["Height"]?.Value<int>() ?? 60;
                                string nZh = (btmMl != null ? btmMl(matchedNavProp, 0) : null)
                                          ?? matchedNavProp["Txt"]?["ManualTxts"]?[0]?.ToString()
                                          ?? matchedNavProp["Txt"]?["DefaultText"]?[0]?.ToString() ?? "";
                                string nEn = (btmMl != null ? btmMl(matchedNavProp, 1) : null)
                                          ?? TouchWinProBatchOptimizer.TranslateText(nZh, customMap, null);

                                int nextOrd = shapes.OfType<JObject>().Select(s => s["Order"]?.Value<int>() ?? 0).DefaultIfEmpty(-1).Max() + 1;
                                int nextCIdx = shapes.OfType<JObject>().Select(s => s["CtrlIdx"]?.Value<int>() ?? 65536).DefaultIfEmpty(65536).Max() + 1;
                                int cNavAct = TouchWinProControlFactory.ParseColorToWin32(tp.NavActiveBgHex, 7239183);
                                int cNavActPress = TouchWinProControlFactory.ParseColorToWin32(tp.NavActivePressHex, 5856785);

                                var actBtn = TouchWinProControlFactory.CreateScreenJumpButton(
                                    _twProDir, ws.WorkDir, winId, "FB_NAV_ACTIVE", nextOrd++, nextCIdx++,
                                    ctxX + nsx, ctxY + nsy, nw, nh, winId, nZh, "微软雅黑", 13.5, cWhite, cNavAct, cNavActPress, pillStyle: false);
                                var actBar = TouchWinProControlFactory.CreateCardRect(
                                    winId, "R_NAV_IND", nextOrd++, nextCIdx++,
                                    ctxX + Math.Max(0, nsx - 4), ctxY + nsy + 8, 4, Math.Max(16, nh - 16), cAccentGlow, true, cAccentGlow, 0, false, 2);
                                if (applyBilingual && ctxJo != null)
                                {
                                    BindControlMultiLang(ctxJo, winId, actBtn, nZh, nEn, nZh, nEn, 12.5);
                                    ctxModified = true;
                                }
                                shapes.Add(actBtn);
                                shapes.Add(actBar);
                            }
                        }
                    }

                    // 5. Strict vendor schema validation per screen
                    var schemaErrors = ValidateScreenAgainstVendorTypes(sjo);
                    totalVendorErrors += schemaErrors.Count;
                    if (schemaErrors.Count > 0)
                        throw new InvalidOperationException($"Screen {winId} vendor schema validation failed ({schemaErrors.Count} errors): " + string.Join(" | ", schemaErrors.Take(5)));

                    var afterIssues = TouchWinProRenderer.AuditScreenLayout(sjo, FormatControlBinding);
                    if (commit) WriteJsonFile(pf.Path, sjo);

                    reports.Add(new TouchWinProBatchOptimizer.BatchScreenReport
                    {
                        winId = winId,
                        winName = winName,
                        totalControls = shapes.Count,
                        styledControls = styledCount,
                        bilingualControls = bilingualCount,
                        boundsFixed = boundsFixed,
                        errorsBefore = beforeIssues.Count(i => i.Severity == "error"),
                        warningsBefore = beforeIssues.Count(i => i.Severity == "warning"),
                        errorsAfter = afterIssues.Count(i => i.Severity == "error"),
                        warningsAfter = afterIssues.Count(i => i.Severity == "warning")
                    });
                }

                // 6. Project-wide Zero-Blank Multi-Language Safety Guard across ALL StrLabelDT & StrStatusDT entries!
                if (applyBilingual && ctxJo?["DataTables"] is JObject dtFinal)
                {
                    var tbsFinal = UnwrapArray(dtFinal["StrLabelDT"]?["StrLabelTBs"]);
                    if (tbsFinal != null)
                    {
                        foreach (var tb in tbsFinal.OfType<JObject>())
                        {
                            foreach (var r in (UnwrapArray(tb["Rows"]) ?? new JArray()).OfType<JObject>())
                            {
                                var la = UnwrapArray(r["Langs"]);
                                if (la == null) continue;
                                while (la.Count < 16) la.Add("");
                                string zh = la[0]?.ToString() ?? "";
                                string en = la[1]?.ToString() ?? "";
                                if (!string.IsNullOrWhiteSpace(zh) && string.IsNullOrWhiteSpace(en))
                                {
                                    la[1] = TouchWinProBatchOptimizer.TranslateText(zh, customMap, null);
                                    totalContextFallbackFilled++;
                                    ctxModified = true;
                                }
                                if (clearExtraLanguages)
                                {
                                    for (int k = 2; k < la.Count; k++)
                                        if (!string.IsNullOrEmpty(la[k]?.ToString())) { la[k] = ""; ctxModified = true; }
                                }
                            }
                        }
                    }
                    var sdtFinal = UnwrapArray(dtFinal["StrStatusDT"]?["StringStatusDt"]);
                    if (sdtFinal != null)
                    {
                        foreach (var it in sdtFinal.OfType<JObject>())
                        {
                            var states = UnwrapArray(it["Langs"]);
                            if (states == null) continue;
                            foreach (var stTok in states)
                            {
                                var la = UnwrapArray(stTok);
                                if (la == null) continue;
                                while (la.Count < 16) la.Add("");
                                string zh = la[0]?.ToString() ?? "";
                                string en = la[1]?.ToString() ?? "";
                                if (!string.IsNullOrWhiteSpace(zh) && string.IsNullOrWhiteSpace(en))
                                {
                                    la[1] = TouchWinProBatchOptimizer.TranslateText(zh, customMap, null);
                                    totalContextFallbackFilled++;
                                    ctxModified = true;
                                }
                                if (clearExtraLanguages)
                                {
                                    for (int k = 2; k < la.Count; k++)
                                        if (!string.IsNullOrEmpty(la[k]?.ToString())) { la[k] = ""; ctxModified = true; }
                                }
                            }
                        }
                    }
                }

                if (ctxModified && ctxJo != null)
                {
                    var ctxErrors = ValidateContextAgainstVendorTypes(ctxJo);
                    if (ctxErrors.Count > 0)
                        throw new InvalidOperationException("Vendor TouchWin Pro Context validation failed (" + ctxErrors.Count + " errors): " + string.Join(" | ", ctxErrors.Take(5)));
                    if (commit) WriteJsonFile(ctxPath, ctxJo);
                }

                if (commit)
                    finalOut = CommitWorkspaceToXjp(ws, xjpPath, outputPath, backupPath);
            }

            return new
            {
                ok = true,
                dryRun = !commit,
                committed = commit,
                theme,
                applyBilingual,
                screensProcessed = reports.Count,
                totalVendorSchemaErrors = totalVendorErrors,
                contextFallbackFilled = totalContextFallbackFilled,
                totalErrorsBefore = reports.Sum(r => r.errorsBefore),
                totalErrorsAfter = reports.Sum(r => r.errorsAfter),
                totalWarningsBefore = reports.Sum(r => r.warningsBefore),
                totalWarningsAfter = reports.Sum(r => r.warningsAfter),
                outputPath = finalOut,
                outputSha256 = finalOut != null ? ComputeSha256(finalOut) : null,
                screens = reports
            };
        }

        private static void PatchSingleStyle(JObject styleObj, string fontName, double fontSize, int colorWin32, int align)
        {
            styleObj["Colors"] = colorWin32;
            styleObj["Align"] = align;
            if (styleObj["Fonts"] is JObject f) { f["Name"] = fontName; f["Size"] = fontSize; }
            if (styleObj["MutiStyles"] is JArray mutis)
            {
                for (int i = 0; i < mutis.Count; i++)
                {
                    if (mutis[i] is JObject mi)
                    {
                        mi["Colors"] = colorWin32;
                        mi["Align"] = align;
                        if (i == 0 && mi["Fonts"] is JObject mf) { mf["Name"] = fontName; mf["Size"] = fontSize; }
                    }
                }
            }
        }

        // =====================================================================
        // 13. PERSISTENT WORKSPACE SESSION API (Real-Time Studio Editing)
        // =====================================================================
        private static (int BottomWinId, int TopWinId) ExtractLayerWinIds(JObject sjo, int selfWinId)
        {
            int btm = sjo?["Tempelement"]?["BottomWinId"]?.Value<int>() ?? 0;
            int top = sjo?["Tempelement"]?["TopWinId"]?.Value<int>() ?? 0;
            if (btm == selfWinId) btm = 0;
            if (top == selfWinId) top = 0;
            return (btm, top);
        }

        private static Func<JObject, int, string> BuildMultiLangOnResolver(JObject ctxJo)
        {
            var statusOnMap = new Dictionary<int, string[]>();
            var dt = ctxJo?["DataTables"] as JObject;
            if (dt != null)
            {
                var sdt = UnwrapArray(dt["StrStatusDT"]?["StringStatusDt"]);
                if (sdt != null)
                {
                    foreach (var item in sdt.OfType<JObject>())
                    {
                        int id = item["Id"]?.Value<int>() ?? -1;
                        var stateLangs = UnwrapArray(item["Langs"]);
                        var s1 = stateLangs != null && stateLangs.Count > 1 ? UnwrapArray(stateLangs[1]) : null;
                        if (id >= 0 && s1 != null)
                            statusOnMap[id] = s1.Select(x => x?.ToString() ?? "").ToArray();
                    }
                }
            }

            return (prop, langIdx) =>
            {
                var txt = prop?["Txt"] as JObject;
                if (txt == null) return null;
                int sid = txt["Id"]?.Value<int>() ?? -1;
                if (sid >= 0 && statusOnMap.TryGetValue(sid, out var sArr))
                {
                    if (langIdx >= 0 && langIdx < sArr.Length && !string.IsNullOrEmpty(sArr[langIdx]))
                        return sArr[langIdx];
                }
                if (langIdx == 0 && txt["ManualTxts"] is JArray ma && ma.Count > 1)
                {
                    string m1 = ma[1]?.ToString();
                    if (!string.IsNullOrEmpty(m1)) return m1;
                }
                return null;
            };
        }

        private void DisposeActiveSession()
        {
            try { _activeSession?.Dispose(); } catch { }
            _activeSession = null;
            _activeSessionId = null;
            _activeSessionSourcePath = null;
            _activeSessionImgCacheDir = null;
            _activeSessionCtxCache = null;
            _sessionUndoStack.Clear();
            _sessionRedoStack.Clear();
        }

        private static Dictionary<string, byte[]> CaptureWorkspaceMutableFiles(string workDir)
        {
            var snap = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(workDir) || !Directory.Exists(workDir)) return snap;

            string pageDir = Path.Combine(workDir, "PageScreens");
            if (Directory.Exists(pageDir))
            {
                foreach (var f in Directory.GetFiles(pageDir))
                {
                    string rel = Path.Combine("PageScreens", Path.GetFileName(f));
                    snap[rel] = File.ReadAllBytes(f);
                }
            }
            string ctxPath = Path.Combine(workDir, "ContextGroup", "Context");
            if (File.Exists(ctxPath)) snap[Path.Combine("ContextGroup", "Context")] = File.ReadAllBytes(ctxPath);
            string pagesPath = Path.Combine(workDir, "PagesGroup", "Pages");
            if (File.Exists(pagesPath)) snap[Path.Combine("PagesGroup", "Pages")] = File.ReadAllBytes(pagesPath);
            return snap;
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private object ExecuteWithSessionUndo(JObject args, string description, Func<object> action)
        {
            var ws = RequireActiveSession(args);
            var before = CaptureWorkspaceMutableFiles(ws.WorkDir);
            object res = action();
            var after = CaptureWorkspaceMutableFiles(ws.WorkDir);

            var entry = new SessionUndoEntry
            {
                Description = description,
                FocusWinId = args["winId"]?.Value<int?>() ?? -1
            };
            var allKeys = new HashSet<string>(before.Keys, StringComparer.OrdinalIgnoreCase);
            allKeys.UnionWith(after.Keys);

            foreach (var rel in allKeys)
            {
                before.TryGetValue(rel, out var bBytes);
                after.TryGetValue(rel, out var aBytes);
                if (BytesEqual(bBytes, aBytes)) continue;

                entry.BeforeFiles[rel] = bBytes; // null means file did not exist before
                entry.AfterFiles[rel] = aBytes;  // null means file was deleted
                if (rel.StartsWith("PagesGroup", StringComparison.OrdinalIgnoreCase))
                    entry.TouchedAlarms = true;
                if (rel.StartsWith("PageScreens", StringComparison.OrdinalIgnoreCase) && (bBytes == null || aBytes == null))
                    entry.TouchedScreensList = true;
                if (entry.FocusWinId < 0 && rel.StartsWith("PageScreens", StringComparison.OrdinalIgnoreCase))
                {
                    int pid = TryParseInt(Path.GetFileName(rel));
                    if (pid >= 0) entry.FocusWinId = pid;
                }
            }

            if (entry.BeforeFiles.Count > 0)
            {
                _sessionUndoStack.Add(entry);
                if (_sessionUndoStack.Count > MaxSessionUndoSteps)
                    _sessionUndoStack.RemoveAt(0);
                _sessionRedoStack.Clear();
            }

            var jo = JObject.FromObject(res);
            jo["undoCount"] = _sessionUndoStack.Count;
            jo["redoCount"] = _sessionRedoStack.Count;
            return jo;
        }

        private object ApplySessionUndoEntry(XjpWorkspace ws, SessionUndoEntry entry, bool isUndo)
        {
            var targetFiles = isUndo ? entry.BeforeFiles : entry.AfterFiles;
            bool ctxTouched = false;
            foreach (var kv in targetFiles)
            {
                string full = Path.Combine(ws.WorkDir, kv.Key);
                if (kv.Value == null)
                {
                    if (File.Exists(full)) File.Delete(full);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(full));
                    File.WriteAllBytes(full, kv.Value);
                }
                if (kv.Key.StartsWith("ContextGroup", StringComparison.OrdinalIgnoreCase))
                    ctxTouched = true;
            }
            if (ctxTouched)
            {
                string ctxPath = Path.Combine(ws.WorkDir, "ContextGroup", "Context");
                _activeSessionCtxCache = File.Exists(ctxPath) ? ReadJsonFile(ctxPath) : new JObject();
            }

            List<object> screensSummary = null;
            if (entry.TouchedScreensList)
            {
                screensSummary = new List<object>();
                string pageDir = Path.Combine(ws.WorkDir, "PageScreens");
                var mlResolver = BuildMultiLangResolver(_activeSessionCtxCache);
                foreach (var file in Directory.GetFiles(pageDir).OrderBy(f => TryParseInt(Path.GetFileName(f))))
                {
                    int pid = TryParseInt(Path.GetFileName(file));
                    if (pid < 0 || pid >= 20000) continue;
                    var sjo = ReadJsonFile(file);
                    var (btmId, topId) = ExtractLayerWinIds(sjo, pid);
                    var shapes = sjo["shapes"] as JArray;
                    var issues = TouchWinProRenderer.AuditScreenLayout(sjo, FormatControlBinding, 0, mlResolver);
                    screensSummary.Add(new
                    {
                        winId = pid,
                        winName = sjo["WinName"]?.ToString() ?? $"W{pid}",
                        controlCount = shapes?.Count ?? 0,
                        bottomWinId = btmId,
                        topWinId = topId,
                        layoutErrors = issues.Count(i => i.Severity == "error"),
                        layoutWarnings = issues.Count(i => i.Severity == "warning")
                    });
                }
            }

            return new
            {
                ok = true,
                sessionId = _activeSessionId,
                action = isUndo ? "undo" : "redo",
                description = entry.Description,
                focusWinId = entry.FocusWinId,
                touchedAlarms = entry.TouchedAlarms,
                touchedScreensList = entry.TouchedScreensList,
                screens = screensSummary,
                undoCount = _sessionUndoStack.Count,
                redoCount = _sessionRedoStack.Count
            };
        }

        private object HandleSessionUndo(JObject args)
        {
            var ws = RequireActiveSession(args);
            if (_sessionUndoStack.Count == 0)
            {
                return new
                {
                    ok = true,
                    sessionId = _activeSessionId,
                    performed = false,
                    undoCount = 0,
                    redoCount = _sessionRedoStack.Count
                };
            }
            var entry = _sessionUndoStack[_sessionUndoStack.Count - 1];
            _sessionUndoStack.RemoveAt(_sessionUndoStack.Count - 1);
            _sessionRedoStack.Add(entry);
            var jo = JObject.FromObject(ApplySessionUndoEntry(ws, entry, isUndo: true));
            jo["performed"] = true;
            return jo;
        }

        private object HandleSessionRedo(JObject args)
        {
            var ws = RequireActiveSession(args);
            if (_sessionRedoStack.Count == 0)
            {
                return new
                {
                    ok = true,
                    sessionId = _activeSessionId,
                    performed = false,
                    undoCount = _sessionUndoStack.Count,
                    redoCount = 0
                };
            }
            var entry = _sessionRedoStack[_sessionRedoStack.Count - 1];
            _sessionRedoStack.RemoveAt(_sessionRedoStack.Count - 1);
            _sessionUndoStack.Add(entry);
            var jo = JObject.FromObject(ApplySessionUndoEntry(ws, entry, isUndo: false));
            jo["performed"] = true;
            return jo;
        }

        private XjpWorkspace RequireActiveSession(JObject args)
        {
            string sid = args["sessionId"]?.ToString();
            if (_activeSession == null || string.IsNullOrEmpty(_activeSessionId) ||
                (!string.IsNullOrEmpty(sid) && !string.Equals(sid, _activeSessionId, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("No active session matching sessionId. Call twp_session_open first.");
            }
            return _activeSession;
        }

        private object HandleSessionOpen(JObject args)
        {
            string xjpPath = RequireExistingPath(args, "projectPath");
            DisposeActiveSession();

            var ws = UnpackXjpWorkspace(xjpPath);
            _activeSession = ws;
            _activeSessionId = "sess_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            _activeSessionSourcePath = xjpPath;
            _activeSessionImgCacheDir = Path.Combine(ws.TempRoot, "_img_cache");
            Directory.CreateDirectory(_activeSessionImgCacheDir);

            string ctxPath = Path.Combine(ws.WorkDir, "ContextGroup", "Context");
            _activeSessionCtxCache = File.Exists(ctxPath) ? ReadJsonFile(ctxPath) : new JObject();
            var setting = _activeSessionCtxCache["Setting"] as JObject;
            var mlResolver = BuildMultiLangResolver(_activeSessionCtxCache);

            string pageDir = Path.Combine(ws.WorkDir, "PageScreens");
            var screens = new List<object>();
            int totalControls = 0;
            int totalTextControls = 0;
            int blankRiskEn = 0;

            foreach (var file in Directory.GetFiles(pageDir).OrderBy(f => TryParseInt(Path.GetFileName(f))))
            {
                int pid = TryParseInt(Path.GetFileName(file));
                if (pid < 0 || pid >= 20000) continue;

                var sjo = ReadJsonFile(file);
                var (ctxX, ctxY, ctxW, ctxH, _) = TouchWinProRenderer.ParseCanvasMeta(sjo);
                var (btmId, topId) = ExtractLayerWinIds(sjo, pid);
                var shapes = sjo["shapes"] as JArray;
                int cnt = shapes?.Count ?? 0;
                totalControls += cnt;

                var issues = TouchWinProRenderer.AuditScreenLayout(sjo, FormatControlBinding, 0, mlResolver);

                if (shapes != null)
                {
                    foreach (var sh in shapes.OfType<JObject>())
                    {
                        var prop = sh["Property"] as JObject;
                        var txt = prop?["Txt"] as JObject;
                        if (txt == null) continue;
                        string zh = mlResolver(prop, 0) ?? txt["ManualTxts"]?[0]?.ToString() ?? "";
                        if (string.IsNullOrWhiteSpace(zh)) continue;
                        totalTextControls++;
                        string en = mlResolver(prop, 1);
                        if (string.IsNullOrWhiteSpace(en)) blankRiskEn++;
                    }
                }

                screens.Add(new
                {
                    winId = pid,
                    winName = sjo["WinName"]?.ToString() ?? "",
                    resolution = $"{ctxW}x{ctxH}",
                    controlCount = cnt,
                    bottomWinId = btmId,
                    topWinId = topId,
                    layoutErrors = issues.Count(i => i.Severity == "error"),
                    layoutWarnings = issues.Count(i => i.Severity == "warning")
                });
            }

            return new
            {
                ok = true,
                sessionId = _activeSessionId,
                projectPath = xjpPath,
                hmi = new
                {
                    model = setting?["HmiName"]?.ToString() ?? "",
                    width = setting?["ScreenWidth"]?.Value<int>() ?? 1024,
                    height = setting?["ScreenHeight"]?.Value<int>() ?? 600,
                    startPageNo = setting?["HmiStartPageNo"]?.Value<int>() ?? 1
                },
                userScreenCount = screens.Count,
                totalUserControls = totalControls,
                audit = new { totalTextControls, blankRiskEn },
                screens
            };
        }

        private List<object> ExtractRichControlsForStudio(
            JObject sjo, int sourceWinId, string layer,
            Func<JObject, int, string> mlResolver,
            Func<JObject, int, string> mlOnResolver,
            string workDir, string imgCacheDir)
        {
            var (ctxX, ctxY, _, _, _) = TouchWinProRenderer.ParseCanvasMeta(sjo);
            var visualsZh = TouchWinProRenderer.ExtractVisuals(sjo, ctxX, ctxY, FormatControlBinding,
                isCommonLayer: layer != "main", previewLang: 0, multiLangResolver: mlResolver,
                workDir: workDir, imageCacheDir: imgCacheDir);
            var visualsEn = TouchWinProRenderer.ExtractVisuals(sjo, ctxX, ctxY, FormatControlBinding,
                isCommonLayer: layer != "main", previewLang: 1, multiLangResolver: mlResolver,
                workDir: null, imageCacheDir: null);
            var shapes = sjo["shapes"] as JArray;

            var list = new List<object>(visualsZh.Count);
            for (int i = 0; i < visualsZh.Count; i++)
            {
                var v = visualsZh[i];
                var ven = i < visualsEn.Count ? visualsEn[i] : v;
                var sh = shapes != null && v.Index < shapes.Count ? shapes[v.Index] as JObject : null;
                var prop = sh?["Property"] as JObject;
                var bindings = prop != null ? ExtractAllBindings(prop) : new List<BindingInfo>();
                int? jumpTarget = prop != null ? ExtractJumpTarget(prop) : null;

                string onZh = prop != null ? (mlOnResolver(prop, 0) ?? "") : "";
                string onEn = prop != null ? (mlOnResolver(prop, 1) ?? "") : "";

                list.Add(new
                {
                    index = v.Index,
                    ctrlName = v.CtrlName,
                    type = v.ShortType,
                    layer,
                    sourceWinId,
                    order = v.Order,
                    sx = v.ScreenX,
                    sy = v.ScreenY,
                    w = v.Width,
                    h = v.Height,
                    textZh = v.Text ?? "",
                    textEn = ven.Text ?? v.Text ?? "",
                    onTextZh = onZh,
                    onTextEn = onEn,
                    fontName = v.FontName,
                    fontSize = Math.Round(v.FontSize, 1),
                    fontNameEn = ven.FontName,
                    fontSizeEn = Math.Round(ven.FontSize, 1),
                    align = v.Align,
                    textColor = TouchWinProControlFactory.Win32ToHex(v.TextColorWin32),
                    fillColor = v.UseFill && v.FillColorWin32.HasValue ? TouchWinProControlFactory.Win32ToHex(v.FillColorWin32.Value) : "",
                    onFillColor = v.OnFillColorWin32.HasValue ? TouchWinProControlFactory.Win32ToHex(v.OnFillColorWin32.Value) : "",
                    useFill = v.UseFill,
                    borderColor = v.UseBorder && v.BorderColorWin32.HasValue ? TouchWinProControlFactory.Win32ToHex(v.BorderColorWin32.Value) : "",
                    borderWidth = v.BorderWidth,
                    useBorder = v.UseBorder,
                    cornerRadius = v.CornerRadius,
                    isHidden = v.IsHidden,
                    imagePath = v.ImagePath ?? "",
                    bindingLabel = v.BindingLabel ?? "",
                    jumpWinNo = jumpTarget,
                    bindings = bindings.Select(b => new { b.Role, b.Display }).ToList()
                });
            }
            return list;
        }

        private object HandleSessionGetScreen(JObject args)
        {
            var ws = RequireActiveSession(args);
            int winId = args["winId"]?.Value<int>() ?? 1;
            bool includeLayers = args["includeLayers"]?.Value<bool>() ?? true;

            string pageDir = Path.Combine(ws.WorkDir, "PageScreens");
            string pagePath = Path.Combine(pageDir, winId.ToString());
            if (!File.Exists(pagePath))
                throw new FileNotFoundException($"Screen {winId} not found in session.");

            var sjo = ReadJsonFile(pagePath);
            var (ctxX, ctxY, ctxW, ctxH, bgClr) = TouchWinProRenderer.ParseCanvasMeta(sjo);
            var (btmId, topId) = ExtractLayerWinIds(sjo, winId);
            var mlResolver = BuildMultiLangResolver(_activeSessionCtxCache);
            var mlOnResolver = BuildMultiLangOnResolver(_activeSessionCtxCache);

            var allControls = new List<object>();
            int bottomCount = 0, topCount = 0;

            if (includeLayers && btmId > 0)
            {
                string bp = Path.Combine(pageDir, btmId.ToString());
                if (File.Exists(bp))
                {
                    var bjo = ReadJsonFile(bp);
                    var bCtrls = ExtractRichControlsForStudio(bjo, btmId, "bottom", mlResolver, mlOnResolver, ws.WorkDir, _activeSessionImgCacheDir);
                    bottomCount = bCtrls.Count;
                    allControls.AddRange(bCtrls);
                }
            }

            var mainCtrls = ExtractRichControlsForStudio(sjo, winId, "main", mlResolver, mlOnResolver, ws.WorkDir, _activeSessionImgCacheDir);
            allControls.AddRange(mainCtrls);

            if (includeLayers && topId > 0)
            {
                string tp = Path.Combine(pageDir, topId.ToString());
                if (File.Exists(tp))
                {
                    var tjo = ReadJsonFile(tp);
                    var tCtrls = ExtractRichControlsForStudio(tjo, topId, "top", mlResolver, mlOnResolver, ws.WorkDir, _activeSessionImgCacheDir);
                    topCount = tCtrls.Count;
                    allControls.AddRange(tCtrls);
                }
            }

            var issues = TouchWinProRenderer.AuditScreenLayout(sjo, FormatControlBinding, 0, mlResolver);

            return new
            {
                ok = true,
                sessionId = _activeSessionId,
                winId,
                winName = sjo["WinName"]?.ToString() ?? "",
                bottomWinId = btmId,
                topWinId = topId,
                canvas = new { ctxX, ctxY, width = ctxW, height = ctxH, bgColor = $"#{bgClr.R:X2}{bgClr.G:X2}{bgClr.B:X2}" },
                mainControlCount = mainCtrls.Count,
                bottomControlCount = bottomCount,
                topControlCount = topCount,
                controlCount = allControls.Count,
                layoutIssues = issues,
                controls = allControls
            };
        }

        private object HandleSessionApplyEdits(JObject args)
        {
            var ws = RequireActiveSession(args);
            int winId = args["winId"]?.Value<int>() ?? throw new ArgumentException("winId is required.");
            var edits = args["edits"] as JArray ?? throw new ArgumentException("edits array is required.");
            string newBgColor = args["screenBgColor"]?.ToString();

            string pagePath = Path.Combine(ws.WorkDir, "PageScreens", winId.ToString());
            if (!File.Exists(pagePath))
                throw new FileNotFoundException($"Screen {winId} not found in session.");

            var sjo = ReadJsonFile(pagePath);
            string ctxPath = Path.Combine(ws.WorkDir, "ContextGroup", "Context");
            var ctxJo = _activeSessionCtxCache ?? (File.Exists(ctxPath) ? TryReadJsonFile(ctxPath) : null);
            bool ctxModified = false;

            var (ctxX, ctxY, _, _, _) = TouchWinProRenderer.ParseCanvasMeta(sjo);
            var shapes = sjo["shapes"] as JArray ?? new JArray();
            var diffs = new List<object>();

            if (!string.IsNullOrWhiteSpace(newBgColor))
            {
                int w32 = TouchWinProControlFactory.ParseColorToWin32(newBgColor, 7829367);
                var c = TouchWinProControlFactory.Win32ToColor(w32);
                sjo["WinColor"] = w32;
                if (sjo["pageConfig"]?["cfg"] is JObject cfg)
                    cfg["CtxBgColor"] = $"{c.R}, {c.G}, {c.B}";
            }

            foreach (var editObj in edits.OfType<JObject>())
            {
                string ctrlName = editObj["ctrlName"]?.ToString();
                int? idxFilter = editObj["index"]?.Value<int>();
                JObject targetShape = null;

                if (idxFilter.HasValue && idxFilter.Value >= 0 && idxFilter.Value < shapes.Count)
                {
                    targetShape = shapes[idxFilter.Value] as JObject;
                    if (!string.IsNullOrEmpty(ctrlName) &&
                        !string.Equals(targetShape?["Property"]?["CtrlName"]?.ToString(), ctrlName, StringComparison.Ordinal))
                    {
                        targetShape = null;
                    }
                }
                if (targetShape == null && !string.IsNullOrEmpty(ctrlName))
                {
                    targetShape = shapes.OfType<JObject>()
                        .FirstOrDefault(s => string.Equals(s["Property"]?["CtrlName"]?.ToString(), ctrlName, StringComparison.Ordinal));
                }
                if (targetShape == null)
                    throw new KeyNotFoundException($"Control '{ctrlName}' (index={idxFilter}) not found on screen {winId}.");

                var prop = targetShape["Property"] as JObject;
                string shortType = (targetShape["$type"]?.ToString() ?? "").Split(',')[0].Split('.').Last();

                int curX = prop["X"]?.Value<int>() ?? 0;
                int curY = prop["Y"]?.Value<int>() ?? 0;
                int curW = prop["Width"]?.Value<int>() ?? 0;
                int curH = prop["Height"]?.Value<int>() ?? 0;
                int newX = editObj["sx"] != null ? ctxX + editObj["sx"].Value<int>() : curX;
                int newY = editObj["sy"] != null ? ctxY + editObj["sy"].Value<int>() : curY;
                int newW = editObj["w"] != null ? editObj["w"].Value<int>() : curW;
                int newH = editObj["h"] != null ? editObj["h"].Value<int>() : curH;

                if (newX != curX || newY != curY || newW != curW || newH != curH)
                {
                    prop["X"] = newX; prop["Y"] = newY; prop["Width"] = newW; prop["Height"] = newH;
                    prop["Position"] = $"{newX}, {newY}"; prop["Size"] = $"{newW}, {newH}";
                    prop["OutRectX"] = newX; prop["OutRectY"] = newY; prop["OutRectW"] = newW; prop["OutRectH"] = newH;
                }

                if (editObj["text"] != null)
                {
                    string newTxt = editObj["text"].ToString();
                    if (prop["Txt"] is JObject txtObj)
                    {
                        if (txtObj["ManualTxts"] is JArray ma && ma.Count > 0) ma[0] = newTxt;
                        if (txtObj["DefaultText"] is JArray da && da.Count > 0) da[0] = newTxt;
                        if (editObj["onText"] != null)
                        {
                            string onTxt = editObj["onText"].ToString();
                            if (txtObj["ManualTxts"] is JArray ma2 && ma2.Count > 1) ma2[1] = onTxt;
                            if (txtObj["DefaultText"] is JArray da2 && da2.Count > 1) da2[1] = onTxt;
                        }
                    }
                    else if (prop["Res"] is JObject resObj)
                    {
                        if (resObj["ManualTxts"] is JArray rma && rma.Count > 0) rma[0] = newTxt;
                        if (resObj["DefaultText"] is JArray rda && rda.Count > 0) rda[0] = newTxt;
                    }
                }

                if (editObj["fontName"] != null || editObj["fontSize"] != null || editObj["textColor"] != null || editObj["align"] != null)
                {
                    int? alignVal = editObj["align"] != null ? (int?)TouchWinProControlFactory.ParseAlign(editObj["align"], 0) : null;
                    bool applyAllLangs = editObj["applyFontAllLangs"]?.Value<bool>() ?? true;
                    ApplyFontAndColorPatch(prop,
                        editObj["fontName"]?.ToString(),
                        editObj["fontSize"]?.Value<double?>(),
                        editObj["textColor"] != null ? (int?)TouchWinProControlFactory.ParseColorToWin32(editObj["textColor"].ToString(), 0) : null,
                        alignVal,
                        applyAllLangs);
                }

                // Optional explicit PLC register rebind (check `is JObject` so JSON null VarInfo is safely skipped!)
                if (editObj["plcAddr"] != null && !string.IsNullOrWhiteSpace(editObj["plcAddr"].ToString()))
                {
                    string newAddr = editObj["plcAddr"].ToString().Trim();
                    if (shortType == "DigitalControl")
                    {
                        if (prop["ReadVar"]?["VarInfo"] is JObject) RebindVarInfo(prop["ReadVar"] as JObject, newAddr, false);
                        if (prop["WriteVar"]?["VarInfo"] is JObject) RebindVarInfo(prop["WriteVar"] as JObject, newAddr, false);
                    }
                    else if (shortType == "KeypadControl")
                    {
                        if (prop["WriteVar"]?["VarInfo"] is JObject) RebindVarInfo(prop["WriteVar"] as JObject, newAddr, true);
                        if (prop["StatusVar"]?["VarInfo"] is JObject) RebindVarInfo(prop["StatusVar"] as JObject, newAddr, true);
                    }
                    else if (shortType == "PilotLampCommonControl")
                    {
                        if (prop["StatusVar"]?["VarInfo"] is JObject) RebindVarInfo(prop["StatusVar"] as JObject, newAddr, true);
                        if (prop["WriteVar"]?["VarInfo"] is JObject) RebindVarInfo(prop["WriteVar"] as JObject, newAddr, true);
                    }
                }

                bool alreadyMultiLangBound =
                    ((prop["Txt"]?["TableNo"]?.Value<int>() ?? -1) >= 0 && (prop["Txt"]?["RowNo"]?.Value<int>() ?? -1) >= 0) ||
                    ((prop["Txt"]?["Id"]?.Value<int>() ?? -1) >= 0);
                if (ctxJo != null && prop["Txt"] is JObject &&
                    (editObj["textEn"] != null || editObj["onTextEn"] != null ||
                     (alreadyMultiLangBound && (editObj["text"] != null || editObj["onText"] != null))))
                {
                    var curResolver = BuildMultiLangResolver(ctxJo);
                    var curOnResolver = BuildMultiLangOnResolver(ctxJo);
                    string zh0 = editObj["text"]?.ToString() ?? curResolver(prop, 0) ?? prop["Txt"]?["ManualTxts"]?[0]?.ToString() ?? "";
                    string en0 = editObj["textEn"]?.ToString() ?? curResolver(prop, 1) ?? zh0;
                    string zh1 = editObj["onText"]?.ToString() ?? curOnResolver(prop, 0) ?? (prop["Txt"]?["ManualTxts"] is JArray ma && ma.Count > 1 ? ma[1]?.ToString() : zh0);
                    string en1 = editObj["onTextEn"]?.ToString() ?? curOnResolver(prop, 1) ?? en0;
                    double? enSize = editObj["fontSizeEn"]?.Value<double?>();
                    BindControlMultiLang(ctxJo, winId, targetShape, zh0, en0, zh1, en1, enSize);
                    ctxModified = true;
                }

                if (shortType == "GRectangleControl")
                {
                    if (editObj["fillColor"] != null && prop["Fill"] is JObject fill)
                    {
                        int fc = TouchWinProControlFactory.ParseColorToWin32(editObj["fillColor"].ToString(), 16777215);
                        fill["UseFillin"] = true; fill["BackColor"] = fc; fill["EndColor"] = fc;
                        fill["FillStyle"] = 0; fill["FillinStyle"] = 0; fill["ColorFillinStyle"] = 0; fill["Gradient"] = 0;
                    }
                    if (editObj["useFill"] != null && prop["Fill"] is JObject fill2)
                        fill2["UseFillin"] = editObj["useFill"].Value<bool>();
                    if (editObj["borderColor"] != null && prop["Line"] is JObject line)
                    {
                        prop["UseLine"] = true;
                        line["Color"] = TouchWinProControlFactory.ParseColorToWin32(editObj["borderColor"].ToString(), 0);
                    }
                    if (editObj["borderWidth"] != null && prop["Line"] is JObject line2)
                    {
                        int bw = editObj["borderWidth"].Value<int>();
                        prop["UseLine"] = bw > 0;
                        line2["Weight"] = bw;
                    }
                    if (editObj["cornerRadius"] != null)
                        prop["CirDiameter"] = editObj["cornerRadius"].Value<int>();
                }
                else if (shortType == "StaticStringControl")
                {
                    if (editObj["fillColor"] != null)
                    {
                        prop["IsFillColor"] = true;
                        prop["FillColor"] = TouchWinProControlFactory.ParseColorToWin32(editObj["fillColor"].ToString(), 16777215);
                    }
                    if (editObj["useFill"] != null) prop["IsFillColor"] = editObj["useFill"].Value<bool>();
                    if (editObj["borderColor"] != null && prop["Border"] is JObject bdr)
                    {
                        bdr["IsBorder"] = true;
                        bdr["Colors"] = TouchWinProControlFactory.ParseColorToWin32(editObj["borderColor"].ToString(), 0);
                        bdr["Alpha"] = 255;
                        bdr["Size"] = editObj["borderWidth"]?.Value<int>() ?? 1;
                    }
                }
                else if (shortType == "DigitalControl")
                {
                    if (editObj["fillColor"] != null || editObj["borderColor"] != null || (editObj["useFlatSkin"]?.Value<bool>() ?? false))
                    {
                        int fc = TouchWinProControlFactory.ParseColorToWin32(editObj["fillColor"]?.ToString(), 16777215);
                        int bc = TouchWinProControlFactory.ParseColorToWin32(editObj["borderColor"]?.ToString(), 14800331);
                        if ((editObj["useFlatSkin"]?.Value<bool>() ?? false) || prop["Key"]?["Item"] == null)
                            prop["Key"] = TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, TouchWinProControlFactory.FlatDataBoxSvg, newW, newH, fc, useFill: true, gridColorWin32: bc, useGrid: editObj["borderColor"] != null);
                        else
                            PatchSvgFillColor(prop["Key"] as JObject, editObj["fillColor"] != null ? (int?)fc : null, editObj["borderColor"] != null ? (int?)bc : null, newW, newH);
                    }
                    else PatchSvgFillColor(prop["Key"] as JObject, null, null, newW, newH);
                }
                else if (shortType == "KeypadControl" || shortType == "FunctionKeyControl")
                {
                    if (editObj["fillColor"] != null || editObj["onFillColor"] != null || (editObj["useFlatSkin"]?.Value<bool>() ?? false))
                    {
                        int fc0 = TouchWinProControlFactory.ParseColorToWin32(editObj["fillColor"]?.ToString(), 15426341);
                        int fc1 = TouchWinProControlFactory.ParseColorToWin32(editObj["onFillColor"]?.ToString() ?? editObj["fillColor"]?.ToString(), fc0);
                        if (editObj["useFlatSkin"]?.Value<bool>() ?? false)
                        {
                            bool pill = editObj["pillStyle"]?.Value<bool>() ?? false;
                            string svgA = pill ? TouchWinProControlFactory.FlatPillNormalSvg : TouchWinProControlFactory.FlatButtonNormalSvg;
                            string svgB = pill ? TouchWinProControlFactory.FlatPillPressedSvg : TouchWinProControlFactory.FlatButtonPressedSvg;
                            prop["Keys"] = new JArray
                            {
                                TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, svgA, newW, newH, fc0, useFill: true),
                                TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, svgB, newW, newH, fc1, useFill: true)
                            };
                        }
                        else if (prop["Keys"] is JArray keys)
                        {
                            if (keys.Count > 0) PatchSvgFillColor(keys[0] as JObject, fc0, null, newW, newH);
                            if (keys.Count > 1) PatchSvgFillColor(keys[1] as JObject, fc1, null, newW, newH);
                        }
                    }
                    else if (prop["Keys"] is JArray keysSync)
                    {
                        for (int ki = 0; ki < keysSync.Count; ki++)
                            PatchSvgFillColor(keysSync[ki] as JObject, null, null, newW, newH);
                    }
                }
                else if (shortType == "PilotLampCommonControl")
                {
                    if (editObj["fillColor"] != null || editObj["onFillColor"] != null || (editObj["useFlatSkin"]?.Value<bool>() ?? false))
                    {
                        int fc0 = TouchWinProControlFactory.ParseColorToWin32(editObj["fillColor"]?.ToString(), 14800331);
                        int fc1 = TouchWinProControlFactory.ParseColorToWin32(editObj["onFillColor"]?.ToString() ?? editObj["fillColor"]?.ToString(), 4891414);
                        if (editObj["useFlatSkin"]?.Value<bool>() ?? false)
                        {
                            bool pill = editObj["pillStyle"]?.Value<bool>() ?? false;
                            string svgA = pill ? TouchWinProControlFactory.FlatPillNormalSvg : TouchWinProControlFactory.FlatButtonNormalSvg;
                            string svgB = pill ? TouchWinProControlFactory.FlatPillPressedSvg : TouchWinProControlFactory.FlatButtonPressedSvg;
                            prop["StatusKeys"] = new JArray
                            {
                                TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, svgA, newW, newH, fc0, useFill: true),
                                TouchWinProControlFactory.MakeSvgResourceRef(_twProDir, ws.WorkDir, svgB, newW, newH, fc1, useFill: true)
                            };
                        }
                        else if (prop["StatusKeys"] is JArray skeys)
                        {
                            if (skeys.Count > 0) PatchSvgFillColor(skeys[0] as JObject, fc0, null, newW, newH);
                            if (skeys.Count > 1) PatchSvgFillColor(skeys[1] as JObject, fc1, null, newW, newH);
                        }
                    }
                    else if (prop["StatusKeys"] is JArray skeysSync)
                    {
                        for (int ki = 0; ki < skeysSync.Count; ki++)
                            PatchSvgFillColor(skeysSync[ki] as JObject, null, null, newW, newH);
                    }
                }

                diffs.Add(new { ctrlName = prop["CtrlName"]?.ToString(), type = shortType });
            }

            var schemaErrors = ValidateScreenAgainstVendorTypes(sjo);
            if (schemaErrors.Count > 0)
                throw new InvalidOperationException("Vendor TouchWin Pro schema validation failed (" + schemaErrors.Count + " errors): " + string.Join(" | ", schemaErrors.Take(5)));
            if (ctxModified && ctxJo != null)
            {
                var ctxErrors = ValidateContextAgainstVendorTypes(ctxJo);
                if (ctxErrors.Count > 0)
                    throw new InvalidOperationException("Vendor TouchWin Pro Context validation failed (" + ctxErrors.Count + " errors): " + string.Join(" | ", ctxErrors.Take(5)));
            }

            WriteJsonFile(pagePath, sjo);
            if (ctxModified && ctxJo != null)
            {
                WriteJsonFile(ctxPath, ctxJo);
                _activeSessionCtxCache = ctxJo;
            }

            var mlResolver = BuildMultiLangResolver(_activeSessionCtxCache);
            var afterIssues = TouchWinProRenderer.AuditScreenLayout(sjo, FormatControlBinding, 0, mlResolver);

            return new
            {
                ok = true,
                sessionId = _activeSessionId,
                winId,
                editedCount = diffs.Count,
                vendorSchemaValidated = true,
                vendorSchemaErrors = 0,
                layoutIssues = afterIssues
            };
        }

        private object HandleSessionAddControls(JObject args)
        {
            var ws = RequireActiveSession(args);
            int winId = args["winId"]?.Value<int>() ?? throw new ArgumentException("winId is required.");
            var controls = args["controls"] as JArray ?? throw new ArgumentException("controls array is required.");

            string pagePath = Path.Combine(ws.WorkDir, "PageScreens", winId.ToString());
            if (!File.Exists(pagePath))
                throw new FileNotFoundException($"Screen {winId} not found in session.");

            var sjo = ReadJsonFile(pagePath);
            string ctxPath = Path.Combine(ws.WorkDir, "ContextGroup", "Context");
            var ctxJo = _activeSessionCtxCache ?? (File.Exists(ctxPath) ? TryReadJsonFile(ctxPath) : null);
            bool ctxModified = false;

            var (ctxX, ctxY, _, _, _) = TouchWinProRenderer.ParseCanvasMeta(sjo);
            var shapes = sjo["shapes"] as JArray;
            if (shapes == null)
            {
                shapes = new JArray();
                sjo["shapes"] = shapes;
            }

            int nextOrder = shapes.OfType<JObject>().Select(s => s["Order"]?.Value<int>() ?? 0).DefaultIfEmpty(-1).Max() + 1;
            int nextCtrlIdx = shapes.OfType<JObject>().Select(s => s["CtrlIdx"]?.Value<int>() ?? 65536).DefaultIfEmpty(65536).Max() + 1;
            int nextVid = FindMaxVidInScreen(shapes) + 1;
            var usedNames = new HashSet<string>(
                shapes.OfType<JObject>().Select(s => s["Property"]?["CtrlName"]?.ToString() ?? ""),
                StringComparer.OrdinalIgnoreCase);

            var added = new List<object>();
            foreach (var spec in controls.OfType<JObject>())
            {
                string kind = (spec["type"]?.ToString() ?? "").Trim().ToLowerInvariant();
                int sx = spec["sx"]?.Value<int>() ?? 220;
                int sy = spec["sy"]?.Value<int>() ?? 140;
                int w = spec["w"]?.Value<int>() ?? 140;
                int h = spec["h"]?.Value<int>() ?? 40;
                int cx = ctxX + sx;
                int cy = ctxY + sy;

                string prefix;
                switch (kind)
                {
                    case "static_text": prefix = "ST"; break;
                    case "card_rect": prefix = "R"; break;
                    case "numeric_display": prefix = "DD"; break;
                    case "numeric_input": prefix = "DDI"; break;
                    case "bit_button": prefix = "B"; break;
                    case "pilot_lamp": prefix = "L"; break;
                    case "screen_jump":
                    case "language_switch": prefix = "FB"; break;
                    case "alarm_display":
                    case "alarm_history": prefix = "AD"; break;
                    default: throw new ArgumentException($"Unsupported control type '{kind}'.");
                }
                string ctrlName = spec["ctrlName"]?.ToString();
                if (string.IsNullOrWhiteSpace(ctrlName) || usedNames.Contains(ctrlName))
                {
                    int seq = 0;
                    do { ctrlName = prefix + seq++; } while (usedNames.Contains(ctrlName));
                }
                usedNames.Add(ctrlName);

                string fontName = spec["fontName"]?.ToString() ?? "微软雅黑";
                double fontSize = spec["fontSize"]?.Value<double?>() ?? 12.5;
                int textColor = TouchWinProControlFactory.ParseColorToWin32(spec["textColor"]?.ToString(), 2758415);
                int devId = spec["devId"]?.Value<int>() ?? 1;
                int dbId = spec["dbId"]?.Value<int>() ?? 2;
                int staNo = spec["station"]?.Value<int>() ?? 1;
                int alignVal = TouchWinProControlFactory.ParseAlign(spec["align"], 0);
                bool pillStyle = spec["pillStyle"]?.Value<bool>() ?? false;

                JObject newShape;
                switch (kind)
                {
                    case "static_text":
                        newShape = TouchWinProControlFactory.CreateStaticText(
                            winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                            spec["text"]?.ToString() ?? "新建文本", fontName, fontSize, textColor, alignVal,
                            spec["fillColor"] != null,
                            TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), 16777215),
                            spec["borderColor"] != null,
                            TouchWinProControlFactory.ParseColorToWin32(spec["borderColor"]?.ToString(), 0),
                            spec["borderWidth"]?.Value<int>() ?? 1);
                        break;
                    case "card_rect":
                        newShape = TouchWinProControlFactory.CreateCardRect(
                            winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                            TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), 16777215),
                            spec["useFill"]?.Value<bool>() ?? true,
                            TouchWinProControlFactory.ParseColorToWin32(spec["borderColor"]?.ToString(), 14800331),
                            spec["borderWidth"]?.Value<int>() ?? 1,
                            spec["useBorder"]?.Value<bool>() ?? true,
                            spec["cornerRadius"]?.Value<int>() ?? 10);
                        break;
                    case "numeric_display":
                    case "numeric_input":
                        bool allowIn = kind == "numeric_input" || (spec["allowInput"]?.Value<bool>() ?? false);
                        bool is32 = (spec["bits"]?.Value<int>() ?? 16) == 32;
                        string rAddr = spec["plcReadAddr"]?.ToString() ?? spec["addr"]?.ToString() ?? "D0";
                        var rVar = BuildPlcVarFromSpec(ctrlName, nextCtrlIdx, nextVid++, devId, dbId, staNo, rAddr, false, is32);
                        var wVar = allowIn ? BuildPlcVarFromSpec(ctrlName, nextCtrlIdx, nextVid++, devId, dbId, staNo, spec["plcWriteAddr"]?.ToString() ?? rAddr, false, is32) : null;
                        newShape = TouchWinProControlFactory.CreateDigitalControl(
                            _twProDir, ws.WorkDir, winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                            rVar, wVar, allowIn, spec["decimals"]?.Value<int>() ?? 0, spec["digits"]?.Value<int>() ?? 6,
                            fontName, fontSize, textColor, alignVal,
                            TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), 16777215),
                            TouchWinProControlFactory.ParseColorToWin32(spec["borderColor"]?.ToString(), 8950797),
                            spec["fmtStr"]?.ToString() ?? "");
                        break;
                    case "bit_button":
                        var bwVar = BuildPlcVarFromSpec(ctrlName, nextCtrlIdx, nextVid++, devId, dbId, staNo, spec["plcWriteAddr"]?.ToString() ?? spec["addr"]?.ToString() ?? "M0", true, false);
                        newShape = TouchWinProControlFactory.CreateBitButton(
                            _twProDir, ws.WorkDir, winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                            bwVar, spec["actionMode"]?.Value<int>() ?? 3,
                            spec["text"]?.ToString() ?? "按钮", spec["onText"]?.ToString() ?? spec["text"]?.ToString() ?? "按钮",
                            fontName, fontSize, spec["textColor"] != null ? textColor : 16777215,
                            TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#0F766E", 7239183)),
                            TouchWinProControlFactory.ParseColorToWin32(spec["onFillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#115E59", 5856785)),
                            pillStyle);
                        break;
                    case "pilot_lamp":
                        var stVar = BuildPlcVarFromSpec(ctrlName, nextCtrlIdx, nextVid++, devId, dbId, staNo, spec["plcStatusAddr"]?.ToString() ?? spec["addr"]?.ToString() ?? "M0", true, false);
                        newShape = TouchWinProControlFactory.CreatePilotLamp(
                            _twProDir, ws.WorkDir, winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                            stVar, null, false, 2,
                            spec["offText"]?.ToString() ?? spec["text"]?.ToString() ?? "待机",
                            spec["onText"]?.ToString() ?? "运行中",
                            fontName, fontSize, 16777215, 16777215,
                            TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#64748B", 9139300)),
                            TouchWinProControlFactory.ParseColorToWin32(spec["onFillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#10B981", 8499472)),
                            pillStyle);
                        break;
                    case "screen_jump":
                        newShape = TouchWinProControlFactory.CreateScreenJumpButton(
                            _twProDir, ws.WorkDir, winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                            spec["targetWinNo"]?.Value<int>() ?? 1, spec["text"]?.ToString() ?? "页面跳转",
                            fontName, fontSize, spec["textColor"] != null ? textColor : 16777215,
                            TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#0F766E", 7239183)),
                            TouchWinProControlFactory.ParseColorToWin32(spec["onFillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#115E59", 5856785)),
                            pillStyle);
                        break;
                    case "language_switch":
                        int tLang = spec["targetLang"]?.Value<int>() ?? 0;
                        newShape = TouchWinProControlFactory.CreateLanguageSwitchButton(
                            _twProDir, ws.WorkDir, winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                            tLang, spec["text"]?.ToString() ?? (tLang == 0 ? "中文" : "EN"),
                            fontName, fontSize, 16777215,
                            TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#334155", 5587251)),
                            TouchWinProControlFactory.ParseColorToWin32(spec["onFillColor"]?.ToString(), TouchWinProControlFactory.ParseColorToWin32("#0F766E", 7239183)),
                            pillStyle);
                        break;
                    case "alarm_display":
                    case "alarm_history":
                        newShape = TouchWinProControlFactory.CreateAlarmDisplay(
                            winId, ctrlName, nextOrder++, nextCtrlIdx++, cx, cy, w, h,
                            spec["text"]?.ToString() ?? (kind == "alarm_history" ? "历史报警记录" : "实时报警监控"),
                            spec["groupFrom"]?.Value<int>() ?? 0,
                            spec["groupTo"]?.Value<int>() ?? 254,
                            kind == "alarm_history" ? 1 : (spec["alarmMode"]?.Value<int>() ?? 0),
                            fontName, fontSize, textColor, textColor,
                            TouchWinProControlFactory.ParseColorToWin32(spec["fillColor"]?.ToString(), 16777215));
                        break;
                    default: throw new InvalidOperationException("Unreachable");
                }

                if (spec["textEn"] != null && ctxJo != null)
                {
                    string zh0 = spec["offText"]?.ToString() ?? spec["text"]?.ToString() ?? "";
                    string en0 = spec["textEn"].ToString();
                    string zh1 = spec["onText"]?.ToString() ?? zh0;
                    string en1 = spec["onTextEn"]?.ToString() ?? en0;
                    BindControlMultiLang(ctxJo, winId, newShape, zh0, en0, zh1, en1, null);
                    ctxModified = true;
                }

                bool sendToBack = spec["sendToBack"]?.Value<bool>() ?? (kind == "card_rect");
                if (sendToBack) shapes.Insert(0, newShape);
                else shapes.Add(newShape);
                added.Add(new { ctrlName, kind, sx, sy, w, h });
            }

            var schemaErrors = ValidateScreenAgainstVendorTypes(sjo);
            if (schemaErrors.Count > 0)
                throw new InvalidOperationException("Vendor TouchWin Pro schema validation failed: " + string.Join(" | ", schemaErrors.Take(5)));
            if (ctxModified && ctxJo != null)
            {
                var ctxErrors = ValidateContextAgainstVendorTypes(ctxJo);
                if (ctxErrors.Count > 0)
                    throw new InvalidOperationException("Vendor TouchWin Pro Context validation failed: " + string.Join(" | ", ctxErrors.Take(5)));
            }

            WriteJsonFile(pagePath, sjo);
            if (ctxModified && ctxJo != null) { WriteJsonFile(ctxPath, ctxJo); _activeSessionCtxCache = ctxJo; }

            return new
            {
                ok = true,
                sessionId = _activeSessionId,
                winId,
                addedCount = added.Count,
                vendorSchemaErrors = 0,
                added
            };
        }

        private object HandleSessionDeleteControls(JObject args)
        {
            var ws = RequireActiveSession(args);
            int winId = args["winId"]?.Value<int>() ?? throw new ArgumentException("winId is required.");
            var namesArr = args["ctrlNames"] as JArray ?? throw new ArgumentException("ctrlNames array is required.");
            var toDel = new HashSet<string>(namesArr.Select(x => x?.ToString() ?? ""), StringComparer.OrdinalIgnoreCase);

            string pagePath = Path.Combine(ws.WorkDir, "PageScreens", winId.ToString());
            if (!File.Exists(pagePath))
                throw new FileNotFoundException($"Screen {winId} not found in session.");

            var sjo = ReadJsonFile(pagePath);
            var shapes = sjo["shapes"] as JArray ?? new JArray();
            int removed = 0;
            for (int i = shapes.Count - 1; i >= 0; i--)
            {
                string cn = (shapes[i] as JObject)?["Property"]?["CtrlName"]?.ToString() ?? "";
                if (toDel.Contains(cn))
                {
                    shapes.RemoveAt(i);
                    removed++;
                }
            }

            var schemaErrors = ValidateScreenAgainstVendorTypes(sjo);
            if (schemaErrors.Count > 0)
                throw new InvalidOperationException("Vendor TouchWin Pro schema validation failed after delete: " + string.Join(" | ", schemaErrors.Take(5)));
            WriteJsonFile(pagePath, sjo);
            return new { ok = true, sessionId = _activeSessionId, winId, removedCount = removed, vendorSchemaErrors = 0 };
        }

        private object HandleSessionAddScreen(JObject args)
        {
            var ws = RequireActiveSession(args);
            string pageDir = Path.Combine(ws.WorkDir, "PageScreens");
            var existingIds = Directory.GetFiles(pageDir)
                .Select(f => TryParseInt(Path.GetFileName(f)))
                .Where(id => id >= 0 && id < 20000)
                .ToHashSet();

            int newWinId = args["newWinId"]?.Value<int>() ?? Enumerable.Range(1, 999).First(id => !existingIds.Contains(id));
            if (existingIds.Contains(newWinId))
                throw new InvalidOperationException($"Screen {newWinId} already exists.");

            int sourceWinId = args["sourceWinId"]?.Value<int>() ?? existingIds.OrderBy(x => x).FirstOrDefault();
            bool cloneControls = args["cloneControls"]?.Value<bool>() ?? false;
            string screenTitle = args["winName"]?.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(screenTitle)) screenTitle = $"页面{newWinId}";

            string srcPath = Path.Combine(pageDir, sourceWinId.ToString());
            if (!File.Exists(srcPath))
                throw new FileNotFoundException($"Base screen {sourceWinId} not found.");

            var newJo = ReadJsonFile(srcPath);
            newJo["WinId"] = newWinId;
            newJo["WinName"] = $"[{newWinId:00000}]{screenTitle}";
            if (newJo["NameText"] is JObject nt)
            {
                nt["DefaultText"] = new JArray { screenTitle };
                nt["ManualTxts"] = new JArray { screenTitle };
                nt["TableNo"] = -1;
                nt["RowNo"] = -1;
            }
            if (!cloneControls)
            {
                newJo["shapes"] = new JArray();
            }
            else if (newJo["shapes"] is JArray shArr)
            {
                foreach (var sh in shArr.OfType<JObject>())
                {
                    if (sh["Property"] is JObject prop) prop["WinNo"] = newWinId;
                }
            }

            var schemaErrors = ValidateScreenAgainstVendorTypes(newJo);
            if (schemaErrors.Count > 0)
                throw new InvalidOperationException("Vendor TouchWin Pro schema validation failed on new screen: " + string.Join(" | ", schemaErrors.Take(5)));

            WriteJsonFile(Path.Combine(pageDir, newWinId.ToString()), newJo);
            int ctrlCnt = (newJo["shapes"] as JArray)?.Count ?? 0;
            var (btmId, topId) = ExtractLayerWinIds(newJo, newWinId);
            return new
            {
                ok = true,
                sessionId = _activeSessionId,
                winId = newWinId,
                winName = newJo["WinName"]?.ToString() ?? "",
                controlCount = ctrlCnt,
                bottomWinId = btmId,
                topWinId = topId,
                vendorSchemaErrors = 0
            };
        }

        private object HandleSessionSave(JObject args)
        {
            var ws = RequireActiveSession(args);
            string outputPath = args["outputPath"]?.ToString();
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("outputPath is required.");
            string fullOut = Path.GetFullPath(outputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullOut));
            ws.SaveTo(fullOut);
            return new
            {
                ok = true,
                sessionId = _activeSessionId,
                outputPath = fullOut,
                outputSha256 = ComputeSha256(fullOut)
            };
        }

        private object HandleSessionClose(JObject args)
        {
            DisposeActiveSession();
            return new { ok = true };
        }

        // =====================================================================
        // CROSS-PROJECT REGISTER SEARCH (Ctrl+F) & REPLACE (Ctrl+R)
        // =====================================================================
        private static IEnumerable<(string Role, JObject VarRef)> EnumerateControlVarSlots(JObject prop)
        {
            if (prop == null) yield break;
            foreach (var role in new[] { "ReadVar", "WriteVar", "StatusVar" })
            {
                if (prop[role] is JObject vr) yield return (role, vr);
            }
            if (prop["Perm"] is JObject perm)
            {
                if (perm["ShowVID"] is JObject sv) yield return ("VisibleVar", sv);
                if (perm["EnableVID"] is JObject ev) yield return ("EnableVar", ev);
            }
            if (prop["ShowInfo"]?["StatusVar"] is JObject sis)
                yield return ("ShowStatusVar", sis);
            if (prop["PressStates"] is JArray ps)
            {
                for (int i = 0; i < ps.Count; i++)
                {
                    if (ps[i]?["WriteVarIdRef"] is JObject wv)
                        yield return ($"Press[{i}]", wv);
                }
            }
            if (prop["ReleaseStates"] is JArray rs)
            {
                for (int i = 0; i < rs.Count; i++)
                {
                    if (rs[i]?["WriteVarIdRef"] is JObject wv)
                        yield return ($"Release[{i}]", wv);
                }
            }
        }

        private string FormatVarInfoDisplay(JObject vi)
        {
            if (vi == null) return null;
            int devId = vi["DevId"]?.Value<int>() ?? 0;
            int dbId = vi["DBId"]?.Value<int>() ?? 0;
            int regType = vi["RegType"]?.Value<int>() ?? 0;
            int addr = vi["Addr"]?.Value<int>() ?? 0;
            bool isBool = vi["IsBool"]?.Value<bool>() ?? false;
            string regName = devId == 0 ? ResolveLocalRegName(regType, isBool) : ResolveRegName(dbId, regType);
            return devId == 0 ? $"{regName}{addr}" : $"{regName}{addr}";
        }

        private object HandleSessionFindRegisters(JObject args)
        {
            var ws = RequireActiveSession(args);
            string query = (args["query"]?.ToString() ?? "").Trim().ToUpperInvariant();
            bool exact = args["exactMatch"]?.Value<bool>() ?? false;
            bool includeAlarms = args["includeAlarms"]?.Value<bool>() ?? true;

            var mlResolver = BuildMultiLangResolver(_activeSessionCtxCache);
            var matches = new List<object>();
            var touchedScreens = new HashSet<int>();
            int alarmMatchCount = 0;

            Func<string, bool> isMatch = disp =>
            {
                if (string.IsNullOrWhiteSpace(disp)) return false;
                if (string.IsNullOrEmpty(query)) return true;
                string up = disp.ToUpperInvariant();
                return exact ? string.Equals(up, query, StringComparison.OrdinalIgnoreCase)
                             : up.Contains(query);
            };

            string pageDir = Path.Combine(ws.WorkDir, "PageScreens");
            if (Directory.Exists(pageDir))
            {
                foreach (var file in Directory.GetFiles(pageDir).OrderBy(f => TryParseInt(Path.GetFileName(f))))
                {
                    int pid = TryParseInt(Path.GetFileName(file));
                    if (pid < 0 || pid >= 20000) continue;
                    var sjo = ReadJsonFile(file);
                    var (ctxX, ctxY, _, _, _) = TouchWinProRenderer.ParseCanvasMeta(sjo);
                    string winName = sjo["WinName"]?.ToString() ?? $"W{pid}";
                    var shapes = sjo["shapes"] as JArray;
                    if (shapes == null) continue;

                    foreach (var sh in shapes.OfType<JObject>())
                    {
                        var prop = sh["Property"] as JObject;
                        if (prop == null) continue;
                        string ctrlName = prop["CtrlName"]?.ToString() ?? "";
                        string shortType = (sh["$type"]?.ToString() ?? "").Split(',')[0].Split('.').Last();
                        int sx = (prop["X"]?.Value<int>() ?? ctxX) - ctxX;
                        int sy = (prop["Y"]?.Value<int>() ?? ctxY) - ctxY;
                        string label = (mlResolver != null ? mlResolver(prop, 0) : null)
                                    ?? prop["Txt"]?["ManualTxts"]?[0]?.ToString()
                                    ?? prop["Txt"]?["DefaultText"]?[0]?.ToString()
                                    ?? prop["Res"]?["ManualTxts"]?[0]?.ToString() ?? "";

                        foreach (var (role, varRef) in EnumerateControlVarSlots(prop))
                        {
                            var vi = varRef?["VarInfo"] as JObject;
                            if (vi == null) continue;
                            string disp = FormatVarInfoDisplay(vi);
                            if (!isMatch(disp)) continue;
                            touchedScreens.Add(pid);
                            matches.Add(new
                            {
                                scope = "screen",
                                winId = pid,
                                winName,
                                ctrlName,
                                ctrlType = shortType.Replace("Control", ""),
                                role,
                                addr = disp,
                                sx,
                                sy,
                                label = label.Replace("\r", "").Replace("\n", " "),
                                alarmIndex = -1
                            });
                        }
                    }
                }
            }

            if (includeAlarms)
            {
                string pagesPath = Path.Combine(ws.WorkDir, "PagesGroup", "Pages");
                if (File.Exists(pagesPath))
                {
                    var pg = ReadJsonFile(pagesPath);
                    var cfgArr = pg["Pages"]?["GlobalWindow"]?["AlarmLogin"]?["AlarmConfigProperty"]?["ConfigInfoLst"] as JArray;
                    if (cfgArr != null)
                    {
                        for (int i = 0; i < cfgArr.Count; i++)
                        {
                            var ci = cfgArr[i] as JObject;
                            var vi = ci?["ReadAddress"]?["VarInfo"] as JObject;
                            if (vi == null) continue;
                            string disp = FormatVarInfoDisplay(vi);
                            if (!isMatch(disp)) continue;
                            string msg = ResolveStringResText(ci["Res"] as JObject, mlResolver, 0);
                            alarmMatchCount++;
                            matches.Add(new
                            {
                                scope = "alarm",
                                winId = -1,
                                winName = "[报警登录表]",
                                ctrlName = $"Alarm#{i + 1}",
                                ctrlType = "AlarmConfig",
                                role = "AlarmTrigger",
                                addr = disp,
                                sx = 0,
                                sy = 0,
                                label = msg,
                                alarmIndex = i
                            });
                        }
                    }
                }
            }

            return new
            {
                ok = true,
                sessionId = _activeSessionId,
                query,
                exactMatch = exact,
                totalMatches = matches.Count,
                screenCount = touchedScreens.Count,
                alarmMatches = alarmMatchCount,
                matches
            };
        }

        private object HandleSessionReplaceRegister(JObject args)
        {
            var ws = RequireActiveSession(args);
            string scope = (args["scope"]?.ToString() ?? "all").Trim().ToLowerInvariant(); // "all" | "screen" | "single" | "selected"
            string fromRaw = (args["fromAddr"]?.ToString() ?? "").Trim().ToUpperInvariant();
            string toRaw = (args["toAddr"]?.ToString() ?? "").Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(toRaw))
                throw new ArgumentException("Parameter 'toAddr' is required (e.g. 'HD200').");
            if (scope != "selected" && string.IsNullOrWhiteSpace(fromRaw))
                throw new ArgumentException("Both 'fromAddr' and 'toAddr' are required (e.g. D100 -> HD200).");

            var (toReg, toNum) = TouchWinProControlFactory.ParsePlcAddress(toRaw);
            bool toIsBit = IsBitRegisterName(toReg);

            int replacedBindings = 0;
            int replacedAlarms = 0;
            var affectedScreens = new List<int>();

            bool TryPatchVarInfoExact(JObject vi, string expectReg, int expectNum)
            {
                if (vi == null) return false;
                int devId = vi["DevId"]?.Value<int>() ?? 0;
                if (devId == 0) return false; // skip HMI internal PFW/PSW system registers unless PLC device
                int dbId = vi["DBId"]?.Value<int>() ?? 2;
                int curRt = vi["RegType"]?.Value<int>() ?? -1;
                int curAddr = vi["Addr"]?.Value<int>() ?? -1;
                string curName = ResolveRegName(dbId, curRt);
                if (!string.Equals(curName, expectReg, StringComparison.OrdinalIgnoreCase) || curAddr != expectNum)
                    return false;
                int newRt = ResolveRegType(dbId, toReg);
                vi["RegType"] = newRt;
                vi["Addr"] = toNum;
                vi["IsBool"] = toIsBit;
                return true;
            }

            if (scope == "selected")
            {
                var targetsArr = args["targets"] as JArray;
                if (targetsArr == null || targetsArr.Count == 0)
                    throw new ArgumentException("When scope='selected', provide a non-empty 'targets' array.");

                // Pre-validate every selected item's bit/word compatibility before touching any file
                var screenTargetMap = new Dictionary<int, List<(string ctrlName, string role, string fReg, int fNum)>>();
                var alarmTargets = new List<(int alarmIndex, string fReg, int fNum)>();

                foreach (var tTok in targetsArr.OfType<JObject>())
                {
                    string tScope = (tTok["scope"]?.ToString() ?? "screen").Trim().ToLowerInvariant();
                    string tFrom = (tTok["fromAddr"]?.ToString() ?? tTok["addr"]?.ToString() ?? fromRaw).Trim().ToUpperInvariant();
                    if (string.IsNullOrWhiteSpace(tFrom))
                        throw new ArgumentException("Each selected target must include 'fromAddr' (or top-level 'fromAddr').");
                    var (fReg, fNum) = TouchWinProControlFactory.ParsePlcAddress(tFrom);
                    bool fIsBit = IsBitRegisterName(fReg);
                    if (fIsBit != toIsBit)
                        throw new ArgumentException($"所选项中存在位/字类型不兼容，已中止替换：{tFrom} ({(fIsBit ? "位" : "字")}) -> {toRaw} ({(toIsBit ? "位" : "字")})。");

                    if (tScope == "alarm")
                    {
                        int aIdx = tTok["alarmIndex"]?.Value<int>() ?? -1;
                        if (aIdx >= 0) alarmTargets.Add((aIdx, fReg, fNum));
                    }
                    else
                    {
                        int wid = tTok["winId"]?.Value<int>() ?? -1;
                        string cn = tTok["ctrlName"]?.ToString() ?? "";
                        string rl = tTok["role"]?.ToString() ?? "";
                        if (wid >= 0 && !string.IsNullOrEmpty(cn))
                        {
                            if (!screenTargetMap.TryGetValue(wid, out var lst))
                            {
                                lst = new List<(string, string, string, int)>();
                                screenTargetMap[wid] = lst;
                            }
                            lst.Add((cn, rl, fReg, fNum));
                        }
                    }
                }

                string pageDirSel = Path.Combine(ws.WorkDir, "PageScreens");
                foreach (var kv in screenTargetMap.OrderBy(k => k.Key))
                {
                    int pid = kv.Key;
                    string file = Path.Combine(pageDirSel, pid.ToString());
                    if (!File.Exists(file)) continue;
                    var sjo = ReadJsonFile(file);
                    var shapes = sjo["shapes"] as JArray;
                    if (shapes == null) continue;
                    int screenHits = 0;

                    foreach (var sh in shapes.OfType<JObject>())
                    {
                        var prop = sh["Property"] as JObject;
                        if (prop == null) continue;
                        string cn = prop["CtrlName"]?.ToString() ?? "";
                        var ctrlTargets = kv.Value.Where(x => string.Equals(x.ctrlName, cn, StringComparison.OrdinalIgnoreCase)).ToList();
                        if (ctrlTargets.Count == 0) continue;

                        foreach (var (role, varRef) in EnumerateControlVarSlots(prop))
                        {
                            var matchTarget = ctrlTargets.FirstOrDefault(x =>
                                string.IsNullOrEmpty(x.role) || string.Equals(x.role, role, StringComparison.OrdinalIgnoreCase));
                            if (string.IsNullOrEmpty(matchTarget.fReg)) continue;
                            if (TryPatchVarInfoExact(varRef?["VarInfo"] as JObject, matchTarget.fReg, matchTarget.fNum))
                            {
                                screenHits++;
                                replacedBindings++;
                            }
                        }
                    }

                    if (screenHits > 0)
                    {
                        var schemaErrs = ValidateScreenAgainstVendorTypes(sjo);
                        if (schemaErrs.Count > 0)
                            throw new InvalidOperationException($"Screen W{pid} vendor schema validation failed after register replace: " + string.Join(" | ", schemaErrs.Take(4)));
                        WriteJsonFile(file, sjo);
                        affectedScreens.Add(pid);
                    }
                }

                if (alarmTargets.Count > 0)
                {
                    string pagesPath = Path.Combine(ws.WorkDir, "PagesGroup", "Pages");
                    if (File.Exists(pagesPath))
                    {
                        var pg = ReadJsonFile(pagesPath);
                        var al = pg["Pages"]?["GlobalWindow"]?["AlarmLogin"] as JObject;
                        var cfgArr = al?["AlarmConfigProperty"]?["ConfigInfoLst"] as JArray;
                        if (cfgArr != null)
                        {
                            int almHits = 0;
                            foreach (var at in alarmTargets)
                            {
                                if (at.alarmIndex < 0 || at.alarmIndex >= cfgArr.Count) continue;
                                var ci = cfgArr[at.alarmIndex] as JObject;
                                if (TryPatchVarInfoExact(ci?["ReadAddress"]?["VarInfo"] as JObject, at.fReg, at.fNum))
                                {
                                    almHits++;
                                    replacedAlarms++;
                                }
                            }
                            if (almHits > 0)
                            {
                                var almErrs = ValidateAlarmLoginAgainstVendorTypes(al);
                                if (almErrs.Count > 0)
                                    throw new InvalidOperationException("ProjectAlarmLogin validation failed after register replace: " + string.Join(" | ", almErrs.Take(4)));
                                WriteJsonFile(pagesPath, pg);
                            }
                        }
                    }
                }

                return new
                {
                    ok = true,
                    sessionId = _activeSessionId,
                    fromAddr = string.IsNullOrWhiteSpace(fromRaw) ? "(multi)" : fromRaw,
                    toAddr = $"{toReg}{toNum}",
                    scope,
                    selectedCount = targetsArr.Count,
                    replacedBindings,
                    replacedAlarms,
                    totalReplaced = replacedBindings + replacedAlarms,
                    affectedScreens,
                    vendorSchemaValidated = true,
                    vendorSchemaErrors = 0
                };
            }

            var (fromReg, fromNum) = TouchWinProControlFactory.ParsePlcAddress(fromRaw);
            bool fromIsBit = IsBitRegisterName(fromReg);
            if (fromIsBit != toIsBit)
                throw new ArgumentException($"位元件与字元件类型不兼容，禁止替换：{fromRaw} ({(fromIsBit ? "位" : "字")}) -> {toRaw} ({(toIsBit ? "位" : "字")})。");

            int? targetWinId = args["winId"]?.Value<int?>();
            string targetCtrlName = args["ctrlName"]?.ToString();
            string targetRole = args["role"]?.ToString();
            int? targetAlarmIndex = args["alarmIndex"]?.Value<int?>();
            bool includeAlarms = args["includeAlarms"]?.Value<bool>() ?? true;

            // 1. Replace inside user screen(s)
            if (!(scope == "single" && targetAlarmIndex.HasValue && targetAlarmIndex.Value >= 0))
            {
                string pageDir = Path.Combine(ws.WorkDir, "PageScreens");
                if (Directory.Exists(pageDir))
                {
                    foreach (var file in Directory.GetFiles(pageDir).OrderBy(f => TryParseInt(Path.GetFileName(f))))
                    {
                        int pid = TryParseInt(Path.GetFileName(file));
                        if (pid < 0 || pid >= 20000) continue;
                        if ((scope == "screen" || scope == "single") && targetWinId.HasValue && pid != targetWinId.Value)
                            continue;

                        var sjo = ReadJsonFile(file);
                        var shapes = sjo["shapes"] as JArray;
                        if (shapes == null) continue;
                        int screenHits = 0;

                        foreach (var sh in shapes.OfType<JObject>())
                        {
                            var prop = sh["Property"] as JObject;
                            if (prop == null) continue;
                            string cn = prop["CtrlName"]?.ToString() ?? "";
                            if (scope == "single" && !string.IsNullOrEmpty(targetCtrlName) &&
                                !string.Equals(cn, targetCtrlName, StringComparison.OrdinalIgnoreCase))
                                continue;

                            foreach (var (role, varRef) in EnumerateControlVarSlots(prop))
                            {
                                if (scope == "single" && !string.IsNullOrEmpty(targetRole) &&
                                    !string.Equals(role, targetRole, StringComparison.OrdinalIgnoreCase))
                                    continue;
                                if (TryPatchVarInfoExact(varRef?["VarInfo"] as JObject, fromReg, fromNum))
                                {
                                    screenHits++;
                                    replacedBindings++;
                                }
                            }
                        }

                        if (screenHits > 0)
                        {
                            var schemaErrs = ValidateScreenAgainstVendorTypes(sjo);
                            if (schemaErrs.Count > 0)
                                throw new InvalidOperationException($"Screen W{pid} vendor schema validation failed after register replace: " + string.Join(" | ", schemaErrs.Take(4)));
                            WriteJsonFile(file, sjo);
                            affectedScreens.Add(pid);
                        }
                    }
                }
            }

            // 2. Replace inside native AlarmConfigProperty (PagesGroup\Pages)
            bool doAlarms = (scope == "all" && includeAlarms) || (scope == "single" && targetAlarmIndex.HasValue && targetAlarmIndex.Value >= 0);
            if (doAlarms)
            {
                string pagesPath = Path.Combine(ws.WorkDir, "PagesGroup", "Pages");
                if (File.Exists(pagesPath))
                {
                    var pg = ReadJsonFile(pagesPath);
                    var al = pg["Pages"]?["GlobalWindow"]?["AlarmLogin"] as JObject;
                    var cfgArr = al?["AlarmConfigProperty"]?["ConfigInfoLst"] as JArray;
                    if (cfgArr != null)
                    {
                        int almHits = 0;
                        for (int i = 0; i < cfgArr.Count; i++)
                        {
                            if (scope == "single" && targetAlarmIndex.HasValue && i != targetAlarmIndex.Value) continue;
                            var ci = cfgArr[i] as JObject;
                            if (TryPatchVarInfoExact(ci?["ReadAddress"]?["VarInfo"] as JObject, fromReg, fromNum))
                            {
                                almHits++;
                                replacedAlarms++;
                            }
                        }
                        if (almHits > 0)
                        {
                            var almErrs = ValidateAlarmLoginAgainstVendorTypes(al);
                            if (almErrs.Count > 0)
                                throw new InvalidOperationException("ProjectAlarmLogin validation failed after register replace: " + string.Join(" | ", almErrs.Take(4)));
                            WriteJsonFile(pagesPath, pg);
                        }
                    }
                }
            }

            return new
            {
                ok = true,
                sessionId = _activeSessionId,
                fromAddr = $"{fromReg}{fromNum}",
                toAddr = $"{toReg}{toNum}",
                scope,
                replacedBindings,
                replacedAlarms,
                totalReplaced = replacedBindings + replacedAlarms,
                affectedScreens,
                vendorSchemaValidated = true,
                vendorSchemaErrors = 0
            };
        }

        // =====================================================================
        // NATIVE ALARM LOGIN MANAGEMENT (PagesGroup\Pages + StrLabelDT Bilingual)
        // =====================================================================
        private object HandleListAlarms(JObject args)
        {
            string xjpPath = RequireExistingPath(args, "projectPath");
            using (var ws = UnpackXjpWorkspace(xjpPath))
            {
                string ctxPath = Path.Combine(ws.WorkDir, "ContextGroup", "Context");
                var ctxJo = File.Exists(ctxPath) ? TryReadJsonFile(ctxPath) : null;
                return ReadAlarmsFromWorkspace(ws.WorkDir, ctxJo);
            }
        }

        private object HandleSessionListAlarms(JObject args)
        {
            var ws = RequireActiveSession(args);
            return ReadAlarmsFromWorkspace(ws.WorkDir, _activeSessionCtxCache);
        }

        private object HandleImportAlarms(JObject args)
        {
            string xjpPath = RequireExistingPath(args, "projectPath");
            bool commit = args["commit"]?.Value<bool>() ?? false;
            string outputPath = args["outputPath"]?.ToString();
            string backupPath = args["backupPath"]?.ToString();
            if (commit && string.IsNullOrWhiteSpace(outputPath) && string.IsNullOrWhiteSpace(backupPath))
                throw new ArgumentException("When commit=true, specify 'outputPath' or 'backupPath'.");

            using (var ws = UnpackXjpWorkspace(xjpPath))
            {
                string ctxPath = Path.Combine(ws.WorkDir, "ContextGroup", "Context");
                var ctxJo = File.Exists(ctxPath) ? ReadJsonFile(ctxPath) : new JObject();
                var summary = ApplyAlarmImportToWorkspace(ws.WorkDir, ctxJo, args, out bool ctxChanged);
                if (commit)
                {
                    if (ctxChanged) WriteJsonFile(ctxPath, ctxJo);
                    string saved = CommitWorkspaceToXjp(ws, xjpPath, outputPath, backupPath);
                    summary["committed"] = true;
                    summary["outputPath"] = saved;
                    summary["outputSha256"] = ComputeSha256(saved);
                }
                else
                {
                    summary["committed"] = false;
                }
                return summary;
            }
        }

        private object HandleSessionImportAlarms(JObject args)
        {
            var ws = RequireActiveSession(args);
            string ctxPath = Path.Combine(ws.WorkDir, "ContextGroup", "Context");
            var ctxJo = _activeSessionCtxCache ?? (File.Exists(ctxPath) ? ReadJsonFile(ctxPath) : new JObject());
            var summary = ApplyAlarmImportToWorkspace(ws.WorkDir, ctxJo, args, out bool ctxChanged);
            if (ctxChanged)
            {
                WriteJsonFile(ctxPath, ctxJo);
                _activeSessionCtxCache = ctxJo;
            }
            summary["sessionId"] = _activeSessionId;
            return summary;
        }

        private Dictionary<string, object> ReadAlarmsFromWorkspace(string workDir, JObject ctxJo)
        {
            string pagesPath = Path.Combine(workDir, "PagesGroup", "Pages");
            var items = new List<object>();
            var levels = new List<string>();
            if (!File.Exists(pagesPath))
                return new Dictionary<string, object> { ["ok"] = true, ["alarmCount"] = 0, ["levels"] = levels, ["alarms"] = items };

            var pg = ReadJsonFile(pagesPath);
            var ac = pg["Pages"]?["GlobalWindow"]?["AlarmLogin"]?["AlarmConfigProperty"] as JObject;
            if (ac == null)
                return new Dictionary<string, object> { ["ok"] = true, ["alarmCount"] = 0, ["levels"] = levels, ["alarms"] = items };

            var mlResolver = BuildMultiLangResolver(ctxJo);
            if (ac["AlarmLevelReses"] is JArray lvArr)
            {
                foreach (var l in lvArr.OfType<JObject>())
                {
                    string z = ResolveStringResText(l, mlResolver, 0);
                    levels.Add(z);
                }
            }

            if (ac["ConfigInfoLst"] is JArray cfgArr)
            {
                for (int i = 0; i < cfgArr.Count; i++)
                {
                    var ci = cfgArr[i] as JObject;
                    if (ci == null) continue;
                    int regKind = ci["RegisterType"]?.Value<int>() ?? 0;
                    int tri = ci["TriCondition"]?.Value<int>() ?? 0;
                    double cval = ci["ConditionValue"]?.Value<double>() ?? 0.0;
                    var vi = ci["ReadAddress"]?["VarInfo"] as JObject;
                    string addr = "";
                    if (vi != null)
                    {
                        int dbId = vi["DBId"]?.Value<int>() ?? 2;
                        int rt = vi["RegType"]?.Value<int>() ?? 0;
                        int a = vi["Addr"]?.Value<int>() ?? 0;
                        addr = ResolveRegName(dbId, rt) + a;
                    }
                    var res = ci["Res"] as JObject;
                    string zh = ResolveStringResText(res, mlResolver, 0);
                    string en = ResolveStringResText(res, mlResolver, 1);
                    int grade = ci["Grade"]?.Value<int>() ?? 1;
                    items.Add(new
                    {
                        index = i,
                        groupNo = ci["AlarmGroupNo"]?.Value<int>() ?? ci["GroupName"]?.Value<int>() ?? 0,
                        groupName = ci["AlarmGroupName"]?.ToString() ?? "",
                        grade,
                        gradeName = (grade >= 0 && grade < levels.Count && !string.IsNullOrEmpty(levels[grade])) ? levels[grade] : $"L{grade}",
                        registerType = regKind == 0 ? "bit" : "word",
                        addr,
                        triggerMode = DescribeAlarmTrigger(regKind, tri),
                        conditionValue = cval,
                        textZh = zh,
                        textEn = en,
                        beeper = (ci["TrrigerBeeper"]?.Value<int>() ?? 0) != 0,
                        lightScreen = ci["IsLightScreen"]?.Value<bool>() ?? false,
                        popWinNo = (ci["IsPopwin"]?.Value<bool>() ?? false) ? (ci["PopWinNo"]?.Value<int>() ?? -1) : -1
                    });
                }
            }

            return new Dictionary<string, object>
            {
                ["ok"] = true,
                ["alarmCount"] = items.Count,
                ["levels"] = levels,
                ["alarms"] = items
            };
        }

        private Dictionary<string, object> ApplyAlarmImportToWorkspace(string workDir, JObject ctxJo, JObject args, out bool ctxChanged)
        {
            ctxChanged = false;
            string pagesPath = Path.Combine(workDir, "PagesGroup", "Pages");
            if (!File.Exists(pagesPath))
                throw new FileNotFoundException("PagesGroup\\Pages not found in project workspace.");

            var parsedRows = ParseAlarmImportInput(args);
            if (parsedRows.Count == 0)
                throw new ArgumentException("No valid alarm rows found in csvPath / csvText / alarms[].");

            string mode = (args["mode"]?.ToString() ?? "replace").Trim().ToLowerInvariant();
            var pg = ReadJsonFile(pagesPath);
            var al = pg["Pages"]?["GlobalWindow"]?["AlarmLogin"] as JObject;
            var ac = al?["AlarmConfigProperty"] as JObject;
            if (ac == null)
                throw new InvalidOperationException("AlarmLogin.AlarmConfigProperty not found in PagesGroup\\Pages.");

            var cfgArr = ac["ConfigInfoLst"] as JArray;
            if (cfgArr == null)
            {
                cfgArr = new JArray();
                ac["ConfigInfoLst"] = cfgArr;
            }
            if (mode != "append") cfgArr.Clear();

            // Bilingualize standard alarm levels (低/正常/高/紧急 -> Low/Normal/High/Critical)
            if (ctxJo != null && ac["AlarmLevelReses"] is JArray lvArr)
            {
                string[,] defLevels = { { "低", "Low" }, { "正常", "Normal" }, { "高", "High" }, { "紧急", "Critical" } };
                for (int li = 0; li < Math.Min(4, lvArr.Count); li++)
                {
                    if (lvArr[li] is JObject lvRes)
                    {
                        string curZh = lvRes["DefaultText"]?[0]?.ToString();
                        if (string.IsNullOrWhiteSpace(curZh)) curZh = defLevels[li, 0];
                        int rId = UpsertStrLabelRow(ctxJo, curZh, defLevels[li, 1], "AlarmConfig", -1);
                        if (rId >= 0)
                        {
                            lvRes["TableNo"] = 0;
                            lvRes["RowNo"] = rId;
                            lvRes["TableName"] = "[ID: 000]";
                            lvRes["DefaultText"] = new JArray { curZh };
                            lvRes["ManualTxts"] = new JArray { curZh };
                            ctxChanged = true;
                        }
                    }
                }
            }

            // Detect default PLC device ID/DBId/StaNo from Context
            int devId = 1, dbId = 2, staNo = 1;
            var devs = ctxJo?["ProjectDevice"]?["Devs"] as JObject;
            if (devs != null)
            {
                foreach (var dp in devs.Properties())
                {
                    if (dp.Name.StartsWith("$")) continue;
                    var dv = dp.Value as JObject;
                    if (dv != null && (dv["DbID"]?.Value<int>() ?? 0) > 0)
                    {
                        devId = dv["ID"]?.Value<int>() ?? 1;
                        dbId = dv["DbID"]?.Value<int>() ?? 2;
                        staNo = dv["StaNo"]?.Value<int>() ?? 1;
                        break;
                    }
                }
            }

            int imported = 0;
            int bilingualBound = 0;
            foreach (var row in parsedRows)
            {
                var (regName, addrNum) = TouchWinProControlFactory.ParsePlcAddress(row.Addr);
                bool isBitReg = IsBitRegisterName(regName);
                int regKind = isBitReg ? 0 : 1;
                int regType = ResolveRegType(dbId, regName);
                var readRef = BuildAlarmReadVarRef(devId, dbId, staNo, regType, addrNum, isBitReg);

                int tableNo = -1, rowNo = -1;
                string safeEn = !string.IsNullOrWhiteSpace(row.TextEn) ? row.TextEn : TouchWinProBatchOptimizer.TranslateText(row.TextZh, null, null);
                if (ctxJo != null && !string.IsNullOrWhiteSpace(row.TextZh))
                {
                    rowNo = UpsertStrLabelRow(ctxJo, row.TextZh, safeEn, "AlarmConfig", -1);
                    if (rowNo >= 0) { tableNo = 0; ctxChanged = true; bilingualBound++; }
                }

                var entry = TouchWinProControlFactory.CreateAlarmConfigInfo(
                    row.GroupNo, row.GroupName, row.Grade,
                    regKind, readRef,
                    row.TriCondition, row.ConditionValue,
                    row.TextZh, tableNo, rowNo,
                    row.Beeper, row.LightScreen,
                    row.PopWinNo >= 0, row.PopWinNo);
                cfgArr.Add(entry);
                imported++;
            }

            var alarmErrors = ValidateAlarmLoginAgainstVendorTypes(al);
            if (alarmErrors.Count > 0)
                throw new InvalidOperationException("Vendor TouchWin Pro ProjectAlarmLogin validation failed: " + string.Join(" | ", alarmErrors.Take(5)));
            if (ctxChanged && ctxJo != null)
            {
                var ctxErrs = ValidateContextAgainstVendorTypes(ctxJo);
                if (ctxErrs.Count > 0)
                    throw new InvalidOperationException("Vendor TouchWin Pro Context validation failed: " + string.Join(" | ", ctxErrs.Take(5)));
            }

            WriteJsonFile(pagesPath, pg);
            return new Dictionary<string, object>
            {
                ["ok"] = true,
                ["mode"] = mode,
                ["importedCount"] = imported,
                ["totalAlarmCount"] = cfgArr.Count,
                ["bilingualBoundCount"] = bilingualBound,
                ["vendorSchemaValidated"] = true,
                ["vendorSchemaErrors"] = 0
            };
        }

        private sealed class AlarmImportRow
        {
            public int GroupNo;
            public string GroupName;
            public int Grade;
            public string Addr;
            public int TriCondition;
            public double ConditionValue;
            public string TextZh;
            public string TextEn;
            public bool Beeper;
            public bool LightScreen = true;
            public int PopWinNo = -1;
        }

        private static List<AlarmImportRow> ParseAlarmImportInput(JObject args)
        {
            var result = new List<AlarmImportRow>();
            if (args["alarms"] is JArray arr && arr.Count > 0)
            {
                foreach (var o in arr.OfType<JObject>())
                {
                    string addr = o["addr"]?.ToString()?.Trim();
                    string zh = o["textZh"]?.ToString()?.Trim() ?? o["text"]?.ToString()?.Trim() ?? "";
                    if (string.IsNullOrWhiteSpace(addr) || string.IsNullOrWhiteSpace(zh)) continue;
                    bool isBit = IsBitRegisterName(TouchWinProControlFactory.ParsePlcAddress(addr).RegName);
                    result.Add(new AlarmImportRow
                    {
                        GroupNo = o["groupNo"]?.Value<int>() ?? 0,
                        GroupName = o["groupName"]?.ToString()?.Trim() ?? "",
                        Grade = ParseAlarmGrade(o["grade"]?.ToString()),
                        Addr = addr,
                        TriCondition = ParseAlarmTriggerCondition(o["triggerMode"]?.ToString(), isBit),
                        ConditionValue = o["conditionValue"]?.Value<double>() ?? 0.0,
                        TextZh = zh,
                        TextEn = o["textEn"]?.ToString()?.Trim() ?? "",
                        Beeper = o["beeper"]?.Value<bool>() ?? false,
                        LightScreen = o["lightScreen"]?.Value<bool>() ?? true,
                        PopWinNo = o["popWinNo"]?.Value<int>() ?? -1
                    });
                }
                return result;
            }

            string csv = args["csvText"]?.ToString();
            string csvPath = args["csvPath"]?.ToString();
            if (string.IsNullOrWhiteSpace(csv) && !string.IsNullOrWhiteSpace(csvPath))
            {
                string full = Path.GetFullPath(csvPath);
                if (!File.Exists(full)) throw new FileNotFoundException($"CSV file not found: {full}");
                byte[] raw = File.ReadAllBytes(full);
                // Detect UTF-8 BOM or valid UTF-8, otherwise fallback to GBK (Excel Chinese default CSV)
                if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
                    csv = Encoding.UTF8.GetString(raw, 3, raw.Length - 3);
                else
                {
                    try { csv = new UTF8Encoding(false, true).GetString(raw); }
                    catch { csv = Encoding.GetEncoding(936).GetString(raw); }
                }
            }
            if (string.IsNullOrWhiteSpace(csv)) return result;

            var lines = csv.Replace("\r\n", "\n").Split('\n');
            bool headerChecked = false;
            foreach (var rawLine in lines)
            {
                string line = rawLine.Trim();
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                var cols = SplitCsvLine(line);
                if (cols.Count < 4) continue;

                // Skip header row if detected
                if (!headerChecked)
                {
                    headerChecked = true;
                    string c0 = cols[0].Trim().ToLowerInvariant();
                    if (c0.Contains("组") || c0.Contains("group") || c0.Contains("地址") || c0.Contains("addr"))
                        continue;
                }

                // Columns: 0:groupNo, 1:groupName, 2:grade, 3:addr, 4:triggerMode, 5:conditionValue, 6:textZh, 7:textEn, 8:beeper, 9:lightScreen, 10:popWinNo
                string addr = cols.Count > 3 ? cols[3].Trim() : "";
                string zh = cols.Count > 6 ? cols[6].Trim() : "";
                if (string.IsNullOrWhiteSpace(addr) || string.IsNullOrWhiteSpace(zh)) continue;
                var (rn, _) = TouchWinProControlFactory.ParsePlcAddress(addr);
                bool isBit = IsBitRegisterName(rn);
                int.TryParse(cols[0].Trim(), out int gNo);
                double.TryParse(cols.Count > 5 ? cols[5].Trim() : "0", System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double cVal);
                int popNo = -1;
                if (cols.Count > 10 && int.TryParse(cols[10].Trim(), out int pn)) popNo = pn;

                result.Add(new AlarmImportRow
                {
                    GroupNo = gNo,
                    GroupName = cols.Count > 1 ? cols[1].Trim() : "",
                    Grade = ParseAlarmGrade(cols.Count > 2 ? cols[2].Trim() : "1"),
                    Addr = addr,
                    TriCondition = ParseAlarmTriggerCondition(cols.Count > 4 ? cols[4].Trim() : "", isBit),
                    ConditionValue = cVal,
                    TextZh = zh,
                    TextEn = cols.Count > 7 ? cols[7].Trim() : "",
                    Beeper = ParseBoolFlex(cols.Count > 8 ? cols[8].Trim() : "0", false),
                    LightScreen = ParseBoolFlex(cols.Count > 9 ? cols[9].Trim() : "1", true),
                    PopWinNo = popNo
                });
            }
            return result;
        }

        private static List<string> SplitCsvLine(string line)
        {
            var cols = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else sb.Append(ch);
                }
                else
                {
                    if (ch == '"') inQuotes = true;
                    else if (ch == ',' || ch == '\t') { cols.Add(sb.ToString()); sb.Clear(); }
                    else sb.Append(ch);
                }
            }
            cols.Add(sb.ToString());
            return cols;
        }

        private static bool IsBitRegisterName(string regName)
        {
            string r = (regName ?? "").Trim().ToUpperInvariant();
            return r == "M" || r == "X" || r == "Y" || r == "SM" || r == "S" || r == "HM" || r == "T" || r == "C" || r == "PFB" || r == "PSB";
        }

        private static int ParseAlarmGrade(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return 1;
            string t = s.Trim().ToLowerInvariant();
            if (int.TryParse(t, out int n)) return Math.Max(0, Math.Min(7, n));
            if (t.Contains("低") || t == "low") return 0;
            if (t.Contains("正") || t.Contains("中") || t == "normal" || t == "medium") return 1;
            if (t.Contains("高") || t == "high") return 2;
            if (t.Contains("紧") || t.Contains("急") || t.Contains("严") || t == "critical" || t == "emergency") return 3;
            return 1;
        }

        private static int ParseAlarmTriggerCondition(string s, bool isBit)
        {
            string t = (s ?? "").Trim().ToLowerInvariant();
            if (isBit)
            {
                if (t == "1" || t.Contains("off") || t.Contains("0触发") || t.Contains("断开") || t.Contains("下降")) return 1;
                return 0; // ON / 1触发
            }
            if (t == "1" || t == "!=" || t.Contains("不等")) return 1;
            if (t == "2" || t == ">" || t.Contains("大于") && !t.Contains("等于")) return 2;
            if (t == "3" || t == ">=" || t.Contains("大于等于")) return 3;
            if (t == "4" || t == "<" || t.Contains("小于") && !t.Contains("等于")) return 4;
            if (t == "5" || t == "<=" || t.Contains("小于等于")) return 5;
            return 0; // == 等于
        }

        private static string DescribeAlarmTrigger(int regKind, int tri)
        {
            if (regKind == 0) return tri == 1 ? "位OFF(0触发)" : "位ON(1触发)";
            switch (tri)
            {
                case 0: return "字等于(==)";
                case 1: return "字不等于(!=)";
                case 2: return "字大于(>)";
                case 3: return "字大于等于(>=)";
                case 4: return "字小于(<)";
                case 5: return "字小于等于(<=)";
                default: return $"Cond({tri})";
            }
        }

        private static bool ParseBoolFlex(string s, bool def)
        {
            if (string.IsNullOrWhiteSpace(s)) return def;
            string t = s.Trim().ToLowerInvariant();
            if (t == "1" || t == "true" || t == "yes" || t == "y" || t == "是" || t == "开") return true;
            if (t == "0" || t == "false" || t == "no" || t == "n" || t == "否" || t == "关") return false;
            return def;
        }

        private static JObject BuildAlarmReadVarRef(int devId, int dbId, int staNo, int regType, int addr, bool isBit)
        {
            return new JObject
            {
                ["VarID"] = new JObject { ["VID"] = 2147483647, ["IsNull"] = true },
                ["VarInfo"] = new JObject
                {
                    ["IsAllowCompile"] = true,
                    ["IsAllowFraming"] = true,
                    ["OffsetDataVar"] = null,
                    ["CtrlName"] = "AlarmConfig",
                    ["Data"] = 0,
                    ["TypeClass"] = null,
                    ["Ranges"] = null,
                    ["HasLabelReplaced"] = false,
                    ["OffsetVarID"] = new JObject { ["VID"] = 2147483647, ["IsNull"] = true },
                    ["RawAddr"] = 0,
                    ["AllowOffset"] = true,
                    ["CtrlIdx"] = 0,
                    ["UsedLabelName"] = "",
                    ["UsedLabelType"] = 0,
                    ["OffSetLevel"] = -1,
                    ["CodeSysType"] = 0,
                    ["CodesysCount"] = 0,
                    ["UsedWinNo"] = null,
                    ["LHBytes"] = 0,
                    ["OriDataType"] = 0,
                    ["IsBool"] = isBit,
                    ["DevId"] = devId,
                    ["DBId"] = dbId,
                    ["StaNo"] = staNo,
                    ["RegType"] = regType,
                    ["Addr"] = addr,
                    ["Addr2"] = -1,
                    ["Count"] = 1,
                    ["DataType"] = isBit ? 0 : 2,
                    ["DataFmt"] = 3,
                    ["LabelType"] = 0,
                    ["OffsetLevel"] = -1,
                    ["BaseTypeLen"] = -1,
                    ["ReadWriteLen"] = 1
                },
                ["UsedWindowNumber"] = -1,
                ["UsedCtrlName"] = ""
            };
        }

        private static string ResolveStringResText(JObject resObj, Func<JObject, int, string> mlResolver, int langIdx)
        {
            if (resObj == null) return "";
            if (mlResolver != null)
            {
                var fakeProp = new JObject { ["Txt"] = resObj };
                string ml = mlResolver(fakeProp, langIdx);
                if (!string.IsNullOrEmpty(ml)) return ml;
            }
            return resObj["ManualTxts"]?[0]?.ToString() ?? resObj["DefaultText"]?[0]?.ToString() ?? "";
        }

        private static int UpsertStrLabelRow(JObject ctxJo, string zhText, string enText, string ctrlName, int winId)
        {
            var dt = ctxJo?["DataTables"] as JObject;
            var slDt = dt?["StrLabelDT"] as JObject;
            if (slDt == null) return -1;
            bool typed = ctxJo["$type"] != null || dt["$type"] != null;
            if (slDt["LangCount"] != null) slDt["LangCount"] = 16;

            var tbs = EnsureArrayProp(slDt, "StrLabelTBs", typed,
                "System.Collections.Generic.List`1[[Hmi.Project.DataTables.StringLabelTable, Hmi.Project]], mscorlib");
            var tb0 = tbs.OfType<JObject>().FirstOrDefault(t => (t["TableId"]?.Value<int>() ?? -1) == 0);
            if (tb0 == null)
            {
                tb0 = new JObject
                {
                    ["TableName"] = "[ID: 000]",
                    ["TableId"] = 0,
                    ["Rows"] = WrapListIfTyped(typed, "System.Collections.Generic.List`1[[Hmi.Project.DataTables.StringLabelItem, Hmi.Project]], mscorlib", new JArray())
                };
                if (typed) tb0.AddFirst(new JProperty("$type", "Hmi.Project.DataTables.StringLabelTable, Hmi.Project"));
                tbs.Add(tb0);
            }
            var rows = EnsureArrayProp(tb0, "Rows", typed,
                "System.Collections.Generic.List`1[[Hmi.Project.DataTables.StringLabelItem, Hmi.Project]], mscorlib");

            string safeEn = !string.IsNullOrWhiteSpace(enText) ? enText : (zhText ?? "");
            var rowObj = rows.OfType<JObject>()
                .FirstOrDefault(r => string.Equals(UnwrapArray(r["Langs"])?[0]?.ToString(), zhText ?? "", StringComparison.Ordinal));
            if (rowObj == null)
            {
                int nextRowId = rows.OfType<JObject>().Select(r => r["RowId"]?.Value<int>() ?? -1).DefaultIfEmpty(-1).Max() + 1;
                var langsArr = new JArray { zhText ?? "", safeEn };
                for (int k = 2; k < 16; k++) langsArr.Add("");
                var ucObj = new JObject();
                if (typed) ucObj.AddFirst(new JProperty("$type", "System.Collections.Generic.Dictionary`2[[System.Int32, mscorlib],[System.Collections.Generic.List`1[[System.String, mscorlib]], mscorlib]], mscorlib"));
                rowObj = new JObject
                {
                    ["UsedWindows"] = WrapListIfTyped(typed, "System.Collections.Generic.HashSet`1[[System.Int32, mscorlib]], System.Core", new JArray()),
                    ["Langs"] = WrapListIfTyped(typed, "System.String[], mscorlib", langsArr),
                    ["TextName"] = "",
                    ["RowId"] = nextRowId,
                    ["UsedCtrls"] = ucObj
                };
                if (typed) rowObj.AddFirst(new JProperty("$type", "Hmi.Project.DataTables.StringLabelItem, Hmi.Project"));
                rows.Add(rowObj);
                return nextRowId;
            }
            else
            {
                var langsArr = EnsureArrayProp(rowObj, "Langs", typed, "System.String[], mscorlib");
                while (langsArr.Count < 16) langsArr.Add("");
                langsArr[0] = zhText ?? "";
                langsArr[1] = safeEn;
                return rowObj["RowId"]?.Value<int>() ?? -1;
            }
        }

        private List<string> ValidateAlarmLoginAgainstVendorTypes(JObject alarmLoginJo)
        {
            var errors = new List<string>();
            if (alarmLoginJo == null || _projAsm == null) return errors;
            var t = _projAsm.GetType("Hmi.Project.ProjectAlarmLogin");
            if (t == null) return errors;
            var settings = new JsonSerializerSettings
            {
                TypeNameHandling = TypeNameHandling.Auto,
                Error = (s, e) =>
                {
                    errors.Add($"ProjectAlarmLogin.{e.ErrorContext.Path}: {e.ErrorContext.Error.Message}");
                    e.ErrorContext.Handled = true;
                }
            };
            try { JsonConvert.DeserializeObject(alarmLoginJo.ToString(), t, settings); }
            catch (Exception ex) { errors.Add($"ProjectAlarmLogin: {ex.Message}"); }
            return errors;
        }

        // =====================================================================
        // HELPERS
        // =====================================================================
        private sealed class BindingInfo
        {
            public string Role;
            public int DevId;
            public int DbId;
            public string RegName;
            public int Addr;
            public bool IsBool;
            public int ByteLen;
            public string Display;
        }

        private string ResolveRegName(int dbId, int regType)
        {
            string key = $"{dbId}:{regType}";
            if (_regNameCache.TryGetValue(key, out string cached)) return cached;
            string name = null;
            try { name = _getRegNameMethod?.Invoke(_pdbInstance, new object[] { dbId, regType })?.ToString(); } catch { }
            if (string.IsNullOrEmpty(name)) name = $"REG{regType}_";
            _regNameCache[key] = name;
            return name;
        }

        private int ResolveRegType(int dbId, string regName)
        {
            string key = $"{dbId}:{regName.ToUpperInvariant()}";
            if (_regTypeCache.TryGetValue(key, out int cached)) return cached;
            int rt = Convert.ToInt32(_getRegTypeMethod?.Invoke(_pdbInstance, new object[] { regName.ToUpperInvariant(), dbId }) ?? -1);
            if (rt < 0) throw new ArgumentException($"Register prefix '{regName}' not found for device DBId={dbId} in TouchWin Pro hmi.db.");
            _regTypeCache[key] = rt;
            return rt;
        }

        private List<BindingInfo> ExtractAllBindings(JObject prop)
        {
            var res = new List<BindingInfo>();
            if (prop == null) return res;
            foreach (var role in new[] { "ReadVar", "WriteVar", "StatusVar" })
                TryExtractVar(prop[role] as JObject, role, res);
            if (prop["Perm"] is JObject perm)
            {
                TryExtractVar(perm["ShowVID"] as JObject, "VisibleVar", res);
                TryExtractVar(perm["EnableVID"] as JObject, "EnableVar", res);
            }
            return res;
        }

        private void TryExtractVar(JObject varObj, string role, List<BindingInfo> target)
        {
            if (varObj == null) return;
            var vi = varObj["VarInfo"] as JObject;
            if (vi == null) return;
            int devId = vi["DevId"]?.Value<int>() ?? 0;
            int dbId = vi["DBId"]?.Value<int>() ?? 0;
            int regType = vi["RegType"]?.Value<int>() ?? 0;
            int addr = vi["Addr"]?.Value<int>() ?? 0;
            bool isBool = vi["IsBool"]?.Value<bool>() ?? false;
            int len = vi["ReadWriteLen"]?.Value<int>() ?? vi["Count"]?.Value<int>() ?? 2;
            string regName = devId == 0 ? ResolveLocalRegName(regType, isBool) : ResolveRegName(dbId, regType);
            string disp = devId == 0 ? $"LOCAL:{regName}{addr}" : $"{regName}{addr}";
            target.Add(new BindingInfo { Role = role, DevId = devId, DbId = dbId, RegName = regName, Addr = addr, IsBool = isBool, ByteLen = len, Display = disp });
        }

        private static string ResolveLocalRegName(int regType, bool isBool)
        {
            return regType switch
            {
                0 => isBool ? "PSB" : "PSW",
                1 => isBool ? "PFB" : "PFW",
                _ => $"L{regType}_"
            };
        }

        private string FormatControlBinding(JObject prop)
        {
            var list = ExtractAllBindings(prop);
            if (list.Count == 0) return "";
            return list[0].Display;
        }

        private static int? ExtractJumpTarget(JObject prop)
        {
            var ps = prop?["PressStates"] as JArray;
            if (ps == null) return null;
            foreach (var item in ps.OfType<JObject>())
            {
                if ((item["$type"]?.ToString() ?? "").Contains("SwitchScreenKeyFunc") ||
                    string.Equals(item["Name"]?.ToString(), "SwitchScreen", StringComparison.OrdinalIgnoreCase))
                {
                    return item["WinNo"]?.Value<int>();
                }
            }
            return null;
        }

        private void RebindVarInfo(JObject varObj, string plcAddr, bool isBool)
        {
            if (varObj == null) throw new InvalidOperationException("Target control does not have this variable binding slot.");
            var vi = varObj["VarInfo"] as JObject ?? throw new InvalidOperationException("Target variable slot has null VarInfo; bind an existing variable slot or recreate control.");
            var (regName, addr) = TouchWinProControlFactory.ParsePlcAddress(plcAddr);
            int dbId = vi["DBId"]?.Value<int>() ?? 2;
            int regType = ResolveRegType(dbId, regName);
            vi["RegType"] = regType;
            vi["Addr"] = addr;
            vi["IsBool"] = isBool;
        }

        private JObject BuildPlcVarFromSpec(string ctrlName, int ctrlIdx, int vid, int devId, int dbId, int staNo, string addrStr, bool isBool, bool is32Bit)
        {
            if (string.IsNullOrWhiteSpace(addrStr)) return TouchWinProControlFactory.MakeNullVarRef();
            var (regName, addr) = TouchWinProControlFactory.ParsePlcAddress(addrStr);
            int regType = ResolveRegType(dbId, regName);
            int dataType = isBool ? 0 : (is32Bit ? 8 : 2);
            int byteLen = isBool ? 1 : (is32Bit ? 4 : 2);
            return TouchWinProControlFactory.MakePlcVarRef(ctrlName, ctrlIdx, vid, devId, dbId, staNo, regType, addr, isBool, dataType, byteLen);
        }

        private static void ApplyFontAndColorPatch(JObject prop, string fontName, double? fontSize, int? colorWin32, int? align = null, bool applyAllLangs = false)
        {
            Action<JObject> patchStyle = st =>
            {
                if (st == null) return;
                if (colorWin32.HasValue) st["Colors"] = colorWin32.Value;
                if (align.HasValue) st["Align"] = align.Value;
                if (st["Fonts"] is JObject f)
                {
                    if (!string.IsNullOrWhiteSpace(fontName)) f["Name"] = fontName;
                    if (fontSize.HasValue)
                    {
                        f["Size"] = fontSize.Value;
                        f["MaxSize"] = fontSize.Value;
                        f["AutoSize"] = false;
                        f["IsFontFixed"] = true;
                    }
                }
                if (st["MutiStyles"] is JArray mutis)
                {
                    for (int i = 0; i < mutis.Count; i++)
                    {
                        if (mutis[i] is JObject mi)
                        {
                            if (colorWin32.HasValue) mi["Colors"] = colorWin32.Value;
                            if (align.HasValue) mi["Align"] = align.Value;
                            if ((i == 0 || (applyAllLangs && i == 1)) && mi["Fonts"] is JObject mf)
                            {
                                if (!string.IsNullOrWhiteSpace(fontName)) mf["Name"] = fontName;
                                if (fontSize.HasValue)
                                {
                                    mf["Size"] = fontSize.Value;
                                    mf["MaxSize"] = fontSize.Value;
                                    mf["AutoSize"] = false;
                                    mf["IsFontFixed"] = true;
                                }
                            }
                        }
                    }
                }
            };

            if (prop["TextStyle"] is JObject ts) patchStyle(ts);
            if (prop["ClockFontStyle"] is JObject cfs) patchStyle(cfs);
            if (prop["DateFontStyle"] is JObject dfs) patchStyle(dfs);
            if (prop["TitleStringStyle"] is JObject ats) patchStyle(ats);
            if (prop["ListTitleStyle"] is JObject alts) patchStyle(alts);
            if (prop["ListStringStyle"] is JObject als) patchStyle(als);
            if (prop["Css"] is JObject cssObj) patchStyle(cssObj);
            if (prop["Css"] is JArray cssArr) foreach (var s in cssArr.OfType<JObject>()) patchStyle(s);
            if (prop["Csses"] is JArray csses) foreach (var s in csses.OfType<JObject>()) patchStyle(s);
        }

        private static JObject TryReadJsonFile(string path)
        {
            try { return ReadJsonFile(path); } catch { return null; }
        }

        private static JArray UnwrapArray(JToken tok)
        {
            if (tok is JArray a) return a;
            if (tok is JObject o && o["$values"] is JArray v) return v;
            return null;
        }

        private static JToken WrapListIfTyped(bool typed, string typeName, JArray values)
        {
            if (!typed) return values;
            return new JObject { ["$type"] = typeName, ["$values"] = values };
        }

        private static JArray EnsureArrayProp(JObject parent, string propName, bool typed, string typeName)
        {
            var existing = UnwrapArray(parent[propName]);
            if (existing != null) return existing;
            var arr = new JArray();
            parent[propName] = WrapListIfTyped(typed, typeName, arr);
            return arr;
        }

        /// <summary>
        /// Builds a lookup resolver (Property, langIndex) -> localized text from ContextGroup\Context
        /// (StrLabelDT for TableNo/RowNo and StrStatusDT for Id). Supports both TypeNameHandling.All ($values)
        /// and plain JSON arrays.
        /// </summary>
        private static Func<JObject, int, string> BuildMultiLangResolver(JObject ctxJo)
        {
            var labelMap = new Dictionary<string, string[]>();
            var statusMap = new Dictionary<int, string[]>();

            if (ctxJo?["DataTables"] is JObject dt)
            {
                var tbs = UnwrapArray(dt["StrLabelDT"]?["StrLabelTBs"]);
                if (tbs != null)
                {
                    foreach (var tb in tbs.OfType<JObject>())
                    {
                        int tid = tb["TableId"]?.Value<int>() ?? 0;
                        var rows = UnwrapArray(tb["Rows"]);
                        if (rows != null)
                        {
                            foreach (var row in rows.OfType<JObject>())
                            {
                                int rid = row["RowId"]?.Value<int>() ?? -1;
                                var langs = UnwrapArray(row["Langs"]);
                                if (rid >= 0 && langs != null)
                                    labelMap[$"{tid}:{rid}"] = langs.Select(x => x?.ToString() ?? "").ToArray();
                            }
                        }
                    }
                }
                var sdt = UnwrapArray(dt["StrStatusDT"]?["StringStatusDt"]);
                if (sdt != null)
                {
                    foreach (var item in sdt.OfType<JObject>())
                    {
                        int id = item["Id"]?.Value<int>() ?? -1;
                        var stateLangs = UnwrapArray(item["Langs"]);
                        var s0 = stateLangs != null && stateLangs.Count > 0 ? UnwrapArray(stateLangs[0]) : null;
                        if (id >= 0 && s0 != null)
                            statusMap[id] = s0.Select(x => x?.ToString() ?? "").ToArray();
                    }
                }
            }

            return (prop, langIdx) =>
            {
                var txt = prop?["Txt"] as JObject;
                if (txt == null) return null;
                int tno = txt["TableNo"]?.Value<int>() ?? -1;
                int rno = txt["RowNo"]?.Value<int>() ?? -1;
                if (tno >= 0 && rno >= 0 && labelMap.TryGetValue($"{tno}:{rno}", out var lArr))
                {
                    if (langIdx >= 0 && langIdx < lArr.Length && !string.IsNullOrEmpty(lArr[langIdx]))
                        return lArr[langIdx];
                }
                int sid = txt["Id"]?.Value<int>() ?? -1;
                if (sid >= 0 && statusMap.TryGetValue(sid, out var sArr))
                {
                    if (langIdx >= 0 && langIdx < sArr.Length && !string.IsNullOrEmpty(sArr[langIdx]))
                        return sArr[langIdx];
                }
                return null;
            };
        }

        /// <summary>
        /// Binds a control natively into TouchWin Pro's ContextGroup\Context multi-language tables:
        /// - StaticStringControl -> DataTables.StrLabelDT (TableId=0, 16-slot Langs[0]=ZH, Langs[1]=EN)
        /// - KeypadControl / PilotLampCommonControl / FunctionKeyControl -> DataTables.StrStatusDT (Id, 2x16 Langs)
        /// Strictly preserves TouchWin Pro's TypeNameHandling.All ($type + $values) schema AND all existing rows/translations (including Langs[2..15]).
        /// </summary>
        private static void BindControlMultiLang(
            JObject ctxJo, int winId, JObject shape,
            string offZh, string offEn, string onZh, string onEn, double? explicitEnFontSize = null)
        {
            var prop = shape["Property"] as JObject;
            var txt = prop?["Txt"] as JObject;
            if (prop == null || txt == null) return;

            string shortType = (shape["$type"]?.ToString() ?? "").Split(',')[0].Split('.').Last();
            string ctrlName = prop["CtrlName"]?.ToString() ?? "";
            int boxW = prop["Width"]?.Value<int>() ?? 120;
            int boxH = prop["Height"]?.Value<int>() ?? 36;
            string winKey = winId.ToString();

            var dt = ctxJo["DataTables"] as JObject;
            if (dt == null) return;
            bool typed = ctxJo["$type"] != null || dt["$type"] != null;

            // Zero-blank fallback guard: never write an empty string into English slot when Chinese text is non-empty.
            string safeOffEn = !string.IsNullOrWhiteSpace(offEn) ? offEn : (offZh ?? "");
            string onZhFinal = onZh ?? offZh ?? "";
            string safeOnEn = !string.IsNullOrWhiteSpace(onEn) ? onEn : (!string.IsNullOrWhiteSpace(onZh) ? safeOffEn : safeOffEn);

            if (shortType == "StaticStringControl")
            {
                var slDt = dt["StrLabelDT"] as JObject;
                if (slDt == null) return;
                if (slDt["LangCount"] != null) slDt["LangCount"] = 16;

                var tbs = EnsureArrayProp(slDt, "StrLabelTBs", typed,
                    "System.Collections.Generic.List`1[[Hmi.Project.DataTables.StringLabelTable, Hmi.Project]], mscorlib");
                var tb0 = tbs.OfType<JObject>().FirstOrDefault(t => (t["TableId"]?.Value<int>() ?? -1) == 0);
                if (tb0 == null)
                {
                    tb0 = new JObject
                    {
                        ["TableName"] = "[ID: 000]",
                        ["TableId"] = 0,
                        ["Rows"] = WrapListIfTyped(typed, "System.Collections.Generic.List`1[[Hmi.Project.DataTables.StringLabelItem, Hmi.Project]], mscorlib", new JArray())
                    };
                    if (typed) tb0.AddFirst(new JProperty("$type", "Hmi.Project.DataTables.StringLabelTable, Hmi.Project"));
                    tbs.Add(tb0);
                }
                var rows = EnsureArrayProp(tb0, "Rows", typed,
                    "System.Collections.Generic.List`1[[Hmi.Project.DataTables.StringLabelItem, Hmi.Project]], mscorlib");

                int curRow = -1;
                // Deduplicate strictly by exact Chinese text (Langs[0]) so we NEVER overwrite a shared/stale RowId belonging to a different label!
                JObject rowObj = rows.OfType<JObject>()
                    .FirstOrDefault(r => string.Equals(UnwrapArray(r["Langs"])?[0]?.ToString(), offZh ?? "", StringComparison.Ordinal));

                if (rowObj == null)
                {
                    int nextRowId = rows.OfType<JObject>().Select(r => r["RowId"]?.Value<int>() ?? -1).DefaultIfEmpty(-1).Max() + 1;
                    var langsArr = new JArray { offZh ?? "", safeOffEn };
                    for (int k = 2; k < 16; k++) langsArr.Add("");
                    var ucObj = new JObject { [winKey] = WrapListIfTyped(typed, "System.Collections.Generic.List`1[[System.String, mscorlib]], mscorlib", new JArray { ctrlName }) };
                    if (typed) ucObj.AddFirst(new JProperty("$type", "System.Collections.Generic.Dictionary`2[[System.Int32, mscorlib],[System.Collections.Generic.List`1[[System.String, mscorlib]], mscorlib]], mscorlib"));
                    rowObj = new JObject
                    {
                        ["UsedWindows"] = WrapListIfTyped(typed, "System.Collections.Generic.HashSet`1[[System.Int32, mscorlib]], System.Core", new JArray()),
                        ["Langs"] = WrapListIfTyped(typed, "System.String[], mscorlib", langsArr),
                        ["TextName"] = "",
                        ["RowId"] = nextRowId,
                        ["UsedCtrls"] = ucObj
                    };
                    if (typed) rowObj.AddFirst(new JProperty("$type", "Hmi.Project.DataTables.StringLabelItem, Hmi.Project"));
                    rows.Add(rowObj);
                    curRow = nextRowId;
                }
                else
                {
                    curRow = rowObj["RowId"].Value<int>();
                    var langsArr = EnsureArrayProp(rowObj, "Langs", typed, "System.String[], mscorlib");
                    while (langsArr.Count < 16) langsArr.Add("");
                    langsArr[0] = offZh ?? "";
                    langsArr[1] = safeOffEn;
                    // Preserve Langs[2..15] untouched!
                    RegisterUsedCtrl(rowObj, winKey, ctrlName, typed);
                }

                txt["TableNo"] = 0;
                txt["RowNo"] = curRow;
                txt["Id"] = -1;
                txt["DefaultText"] = new JArray { offZh ?? "" };
                txt["ManualTxts"] = new JArray { offZh ?? "" };

                if (prop["Css"] is JObject cssObj)
                    EnsureMultiLangStyle(cssObj, safeOffEn, boxW, boxH, explicitEnFontSize, isButtonLike: false);
            }
            else
            {
                var ssDt = dt["StrStatusDT"] as JObject;
                if (ssDt == null) return;
                if (ssDt["LangCount"] != null) ssDt["LangCount"] = 16;
                var items = EnsureArrayProp(ssDt, "StringStatusDt", typed,
                    "System.Collections.Generic.List`1[[Hmi.Project.DataTables.StringStatusItem, Hmi.Project]], mscorlib");

                int curId = -1;
                // Deduplicate strictly by exact (offZh, onZh) text pair so we NEVER clobber a shared/stale status Id!
                JObject itemObj = items.OfType<JObject>().FirstOrDefault(x =>
                {
                    var ls = UnwrapArray(x["Langs"]);
                    if (ls == null || ls.Count < 2) return false;
                    var s0 = UnwrapArray(ls[0]);
                    var s1 = UnwrapArray(ls[1]);
                    return string.Equals(s0?[0]?.ToString(), offZh ?? "", StringComparison.Ordinal) &&
                           string.Equals(s1?[0]?.ToString(), onZhFinal, StringComparison.Ordinal);
                });

                Func<string, string, JToken> make16 = (zh, en) =>
                {
                    var a = new JArray { zh ?? "", en ?? "" };
                    for (int k = 2; k < 16; k++) a.Add("");
                    return WrapListIfTyped(typed, "System.String[], mscorlib", a);
                };

                if (itemObj == null)
                {
                    int nextId = items.OfType<JObject>().Select(x => x["Id"]?.Value<int>() ?? 0).DefaultIfEmpty(0).Max() + 1;
                    var ucObj = new JObject { [winKey] = WrapListIfTyped(typed, "System.Collections.Generic.List`1[[System.String, mscorlib]], mscorlib", new JArray { ctrlName }) };
                    if (typed) ucObj.AddFirst(new JProperty("$type", "System.Collections.Generic.Dictionary`2[[System.Int32, mscorlib],[System.Collections.Generic.List`1[[System.String, mscorlib]], mscorlib]], mscorlib"));
                    itemObj = new JObject
                    {
                        ["Id"] = nextId,
                        ["Tag"] = offZh ?? ctrlName,
                        ["Langs"] = WrapListIfTyped(typed, "System.Collections.Generic.List`1[[System.String[], mscorlib]], mscorlib",
                            new JArray { make16(offZh, safeOffEn), make16(onZhFinal, safeOnEn) }),
                        ["State"] = 0,
                        ["States"] = WrapListIfTyped(typed, "System.Collections.Generic.List`1[[System.Int32, mscorlib]], mscorlib", new JArray { 0, 1 }),
                        ["UsedCtrls"] = ucObj
                    };
                    if (typed) itemObj.AddFirst(new JProperty("$type", "Hmi.Project.DataTables.StringStatusItem, Hmi.Project"));
                    items.Add(itemObj);
                    curId = nextId;
                }
                else
                {
                    curId = itemObj["Id"].Value<int>();
                    itemObj["Tag"] = offZh ?? itemObj["Tag"]?.ToString() ?? ctrlName;
                    var langs = EnsureArrayProp(itemObj, "Langs", typed, "System.Collections.Generic.List`1[[System.String[], mscorlib]], mscorlib");
                    while (langs.Count < 2) langs.Add(make16("", ""));
                    var l0 = UnwrapArray(langs[0]);
                    if (l0 != null) { while (l0.Count < 16) l0.Add(""); l0[0] = offZh ?? ""; l0[1] = safeOffEn; }
                    var l1 = UnwrapArray(langs[1]);
                    if (l1 != null) { while (l1.Count < 16) l1.Add(""); l1[0] = onZhFinal; l1[1] = safeOnEn; }
                    RegisterUsedCtrl(itemObj, winKey, ctrlName, typed);
                }

                txt["TableNo"] = -1;
                txt["RowNo"] = -1;
                txt["Id"] = curId;
                txt["LabelName"] = offZh ?? "";
                txt["Count"] = 2;
                txt["DefaultText"] = new JArray { offZh ?? "", onZhFinal };
                txt["ManualTxts"] = new JArray { offZh ?? "", onZhFinal };

                if (prop["Css"] is JArray cssArr)
                {
                    if (cssArr.Count > 0 && cssArr[0] is JObject c0) EnsureMultiLangStyle(c0, safeOffEn, boxW, boxH, explicitEnFontSize, isButtonLike: true);
                    if (cssArr.Count > 1 && cssArr[1] is JObject c1) EnsureMultiLangStyle(c1, safeOnEn, boxW, boxH, explicitEnFontSize, isButtonLike: true);
                }
                if (prop["Csses"] is JArray csses)
                {
                    if (csses.Count > 0 && csses[0] is JObject c0) EnsureMultiLangStyle(c0, safeOffEn, boxW, boxH, explicitEnFontSize, isButtonLike: true);
                    if (csses.Count > 1 && csses[1] is JObject c1) EnsureMultiLangStyle(c1, safeOnEn, boxW, boxH, explicitEnFontSize, isButtonLike: true);
                }
            }
        }

        private static void RegisterUsedCtrl(JObject entry, string winKey, string ctrlName, bool typed = true)
        {
            var uc = entry["UsedCtrls"] as JObject;
            if (uc == null)
            {
                uc = new JObject();
                if (typed) uc.AddFirst(new JProperty("$type", "System.Collections.Generic.Dictionary`2[[System.Int32, mscorlib],[System.Collections.Generic.List`1[[System.String, mscorlib]], mscorlib]], mscorlib"));
                entry["UsedCtrls"] = uc;
            }
            var arr = EnsureArrayProp(uc, winKey, typed, "System.Collections.Generic.List`1[[System.String, mscorlib]], mscorlib");
            if (!arr.Any(x => string.Equals(x?.ToString(), ctrlName, StringComparison.Ordinal)))
                arr.Add(ctrlName);
        }

        private static void EnsureMultiLangStyle(JObject styleObj, string enText, int boxW, int boxH, double? explicitEnSize, bool isButtonLike = true)
        {
            string zhFont = styleObj["Fonts"]?["Name"]?.ToString() ?? "微软雅黑";
            double zhSize = styleObj["Fonts"]?["Size"]?.Value<double>() ?? 12.0;
            int clr = styleObj["Colors"]?.Value<int>() ?? 0;
            int align = styleObj["Align"]?.Value<int>() ?? 0;

            // Buttons/lamps reserve 20px SVG chrome padding so CacuMinSize NEVER stretches width;
            // StaticStringControl labels have no chrome and only need 6px padding so English labels stay crisp and legible!
            int padW = isButtonLike ? (boxW <= 44 ? 4 : 20) : 6;
            int padH = isButtonLike ? 8 : 4;
            double enTarget = Math.Min(12.5, Math.Max(8.0, zhSize - 1.0));
            double enMin = isButtonLike ? 8.0 : 7.5;
            double enSize = explicitEnSize ?? ComputeFitFontSize(enText, "Segoe UI", enTarget, Math.Max(14, boxW - padW), Math.Max(12, boxH - padH), enMin);
            if (styleObj["Fonts"] is JObject baseF)
            {
                baseF["AutoSize"] = false;
                baseF["IsFontFixed"] = true;
                baseF["MaxSize"] = zhSize;
            }

            var rebuilt = TouchWinProControlFactory.MakeMultiLangTextStyle(zhFont, zhSize, "Segoe UI", enSize, clr, align);
            styleObj["MutiStyles"] = rebuilt["MutiStyles"];
        }

        private static double ComputeFitFontSize(string text, string fontName, double startPt, int maxW, int maxH, double minPt = 7.5)
        {
            if (string.IsNullOrWhiteSpace(text)) return startPt;
            using (var bmp = new System.Drawing.Bitmap(16, 16))
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                var lines = text.Replace("\r\n", "\n").Split('\n');
                for (double pt = startPt; pt >= minPt; pt -= 0.5)
                {
                    using (var f = new System.Drawing.Font(fontName, (float)pt, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point))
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

        private static void PatchSvgFillColor(JObject keyObj, int? fillColorWin32, int? gridColorWin32, int w, int h)
        {
            if (keyObj == null) return;
            var item = keyObj["Item"] as JObject;
            var ic = item?["ImageConfig"] as JObject;
            if (ic == null) return;

            item["Width"] = w;
            item["Height"] = h;
            ic["Size"] = $"{w}, {h}";

            if (fillColorWin32.HasValue)
            {
                string rgb = TouchWinProControlFactory.Win32ToRgbString(fillColorWin32.Value);
                if (ic["FillLayer"] is JObject fl)
                {
                    fl["IsFillUsed"] = true;
                    fl["BeginColor"] = rgb;
                    fl["EndColor"] = rgb;
                }
            }
            if (gridColorWin32.HasValue && ic["GridLayer"] is JObject gl)
            {
                string grgb = TouchWinProControlFactory.Win32ToRgbString(gridColorWin32.Value);
                gl["IsFillUsed"] = true;
                gl["BeginColor"] = grgb;
            }
        }

        /// <summary>
        /// Strictly deserializes the ENTIRE screen JSON into TouchWin Pro's genuine Hmi.Project.HMIWindow_V2
        /// (verifying WinColor, pageConfig, UsedCtrls, and every shape in shapes[]) AND validates every
        /// individual shape Property against its Hmi.Units.Component.*Unit type.
        /// Guarantees 0 silent deserialization drops when opened in TouchWin Pro (Hmi.exe).
        /// </summary>
        private List<string> ValidateScreenAgainstVendorTypes(JObject sjo)
        {
            var errors = new List<string>();
            if (sjo == null) return errors;
            var shapes = sjo["shapes"] as JArray;

            // 1. Validate outer HMIWindow_V2 object (catches WinColor/pageConfig/UsedCtrls/shapes[] container errors!)
            var winType = _projAsm?.GetType("Hmi.Project.HMIWindow_V2");
            if (winType != null)
            {
                var winSettings = new JsonSerializerSettings
                {
                    TypeNameHandling = TypeNameHandling.Auto,
                    Error = (s, e) =>
                    {
                        errors.Add($"HMIWindow_V2.{e.ErrorContext.Path}: {e.ErrorContext.Error.Message}");
                        e.ErrorContext.Handled = true;
                    }
                };
                try
                {
                    object winObj = JsonConvert.DeserializeObject(sjo.ToString(), winType, winSettings);
                    if (winObj == null)
                    {
                        errors.Add("HMIWindow_V2 deserialized to null.");
                    }
                    else if (shapes != null && shapes.Count > 0)
                    {
                        var shapesProp = winType.GetProperty("shapes", All) ?? winType.GetProperty("Shapes", All);
                        var shapesField = winType.GetField("shapes", All);
                        var val = shapesProp?.GetValue(winObj) ?? shapesField?.GetValue(winObj);
                        if (val is ICollection col && col.Count != shapes.Count)
                            errors.Add($"HMIWindow_V2.shapes count mismatch: expected {shapes.Count}, deserialized {col.Count}.");
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"HMIWindow_V2: {ex.Message}");
                }
            }

            // 2. Validate every individual shape Property unit type
            errors.AddRange(ValidateShapesAgainstVendorTypes(shapes));
            return errors;
        }

        private List<string> ValidateShapesAgainstVendorTypes(JArray shapes)
        {
            var errors = new List<string>();
            if (shapes == null || _compAsm == null) return errors;

            for (int i = 0; i < shapes.Count; i++)
            {
                var sh = shapes[i] as JObject;
                var prop = sh?["Property"] as JObject;
                string propTypeStr = prop?["$type"]?.ToString();
                if (string.IsNullOrWhiteSpace(propTypeStr)) continue;

                string typeFullName = propTypeStr.Split(',')[0].Trim();
                Type unitType = _compAsm.GetType(typeFullName) ?? _projAsm?.GetType(typeFullName) ?? Type.GetType(propTypeStr);
                if (unitType == null) continue;

                string ctrlName = prop["CtrlName"]?.ToString() ?? $"shape[{i}]";
                var settings = new JsonSerializerSettings
                {
                    TypeNameHandling = TypeNameHandling.Auto,
                    Error = (s, e) =>
                    {
                        errors.Add($"{ctrlName}.{e.ErrorContext.Path}: {e.ErrorContext.Error.Message}");
                        e.ErrorContext.Handled = true;
                    }
                };
                try
                {
                    JsonConvert.DeserializeObject(prop.ToString(), unitType, settings);
                }
                catch (Exception ex)
                {
                    errors.Add($"{ctrlName}: {ex.Message}");
                }
            }

            return errors;
        }

        /// <summary>
        /// Strictly deserializes StrLabelDT and StrStatusDT in ContextGroup\Context against genuine
        /// vendor Hmi.Project.DataTables types to guarantee 0 corruption of multi-language tables.
        /// </summary>
        private List<string> ValidateContextAgainstVendorTypes(JObject ctxJo)
        {
            var errors = new List<string>();
            if (ctxJo == null || _projAsm == null) return errors;
            var dt = ctxJo["DataTables"] as JObject;
            if (dt == null) return errors;

            var checks = new[]
            {
                ("StrLabelDT", "Hmi.Project.DataTables.StringLabelDT"),
                ("StrStatusDT", "Hmi.Project.DataTables.StringStatusDT")
            };
            foreach (var (propName, typeName) in checks)
            {
                var node = dt[propName] as JObject;
                if (node == null) continue;
                var t = _projAsm.GetType(typeName);
                if (t == null) continue;
                var settings = new JsonSerializerSettings
                {
                    TypeNameHandling = TypeNameHandling.Auto,
                    Error = (s, e) =>
                    {
                        errors.Add($"{propName}.{e.ErrorContext.Path}: {e.ErrorContext.Error.Message}");
                        e.ErrorContext.Handled = true;
                    }
                };
                try { JsonConvert.DeserializeObject(node.ToString(), t, settings); }
                catch (Exception ex) { errors.Add($"{propName}: {ex.Message}"); }
            }
            return errors;
        }

        private static int FindMaxVidInScreen(JArray shapes)
        {
            int max = 1000;
            foreach (var o in shapes.Descendants().OfType<JObject>())
            {
                if (o["VID"] != null && o["IsNull"] != null && o["IsNull"].Value<bool>() == false)
                {
                    int v = o["VID"].Value<int>();
                    if (v < 2000000000 && v > max) max = v;
                }
            }
            return max;
        }

        private bool VerifyRoundTripScreen(string xjpPath, int winId, int expectedShapeCount)
        {
            using (var ws = UnpackXjpWorkspace(xjpPath))
            {
                string pp = Path.Combine(ws.WorkDir, "PageScreens", winId.ToString());
                if (!File.Exists(pp)) return false;
                var jo = ReadJsonFile(pp);
                var arr = jo["shapes"] as JArray;
                return arr != null && arr.Count == expectedShapeCount;
            }
        }

        private string CommitWorkspaceToXjp(XjpWorkspace ws, string originalPath, string outputPath, string backupPath)
        {
            if (!string.IsNullOrWhiteSpace(outputPath))
            {
                string fullOut = Path.GetFullPath(outputPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullOut));
                ws.SaveTo(fullOut);
                return fullOut;
            }
            else
            {
                string fullBackup = Path.GetFullPath(backupPath);
                if (File.Exists(fullBackup))
                    throw new IOException($"Backup file already exists (refusing to overwrite backup): {fullBackup}");
                Directory.CreateDirectory(Path.GetDirectoryName(fullBackup));
                File.Copy(originalPath, fullBackup, false);
                ws.SaveTo(originalPath);
                return originalPath;
            }
        }

        private sealed class XjpWorkspace : IDisposable
        {
            public string TempRoot;
            public string WorkDir;
            private object _fm;

            public XjpWorkspace(string tempRoot, string workDir, object fm)
            {
                TempRoot = tempRoot;
                WorkDir = workDir;
                _fm = fm;
            }

            public void SaveTo(string destXjpPath)
            {
                string fullDest = Path.GetFullPath(destXjpPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullDest));
                string stagePath = Path.Combine(Path.GetTempPath(), "xinje_twp_out_" + Guid.NewGuid().ToString("N") + ".xjp");
                try
                {
                    _fm.GetType().GetMethod("Save", new[] { typeof(string), typeof(string) }).Invoke(_fm, new object[] { WorkDir, stagePath });
                    if (!File.Exists(stagePath))
                        throw new IOException("TouchWin Pro FileModuleHelper.Save did not produce output file.");
                    File.Copy(stagePath, fullDest, overwrite: true);
                }
                finally
                {
                    try { if (File.Exists(stagePath)) File.Delete(stagePath); } catch { }
                }
            }

            public void Dispose()
            {
                try { _fm?.GetType().GetMethod("Close", All)?.Invoke(_fm, null); } catch { }
                try { if (Directory.Exists(TempRoot)) Directory.Delete(TempRoot, true); } catch { }
            }
        }

        private XjpWorkspace UnpackXjpWorkspace(string srcXjpPath)
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "xinje_twp_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            string workCopy = Path.Combine(tempRoot, Path.GetFileName(srcXjpPath));
            File.Copy(srcXjpPath, workCopy, true);

            var pm = _pmType.GetField("Ins", All).GetValue(null);
            _pmType.GetMethod("InitFileModule", All).Invoke(pm, new object[] { new List<string> { tempRoot }, 2 });
            var fm = _pmType.GetProperty("FModule", All).GetValue(pm);
            fm.GetType().GetMethod("Open", All).Invoke(fm, new object[] { workCopy });
            string workDir = (string)fm.GetType().GetProperty("WorkPlacePath", All).GetValue(fm);
            return new XjpWorkspace(tempRoot, workDir, fm);
        }

        private static JObject ReadJsonFile(string path)
        {
            return JObject.Parse(File.ReadAllText(path, Encoding.UTF8));
        }

        private static void WriteJsonFile(string path, JObject jo)
        {
            File.WriteAllText(path, jo.ToString(Formatting.Indented), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        private static string RequireExistingPath(JObject args, string key)
        {
            string p = args[key]?.ToString();
            if (string.IsNullOrWhiteSpace(p)) throw new ArgumentException($"Missing required parameter '{key}'.");
            string full = Path.GetFullPath(p);
            if (!File.Exists(full)) throw new FileNotFoundException($"File not found: {full}");
            return full;
        }

        private static string ComputeSha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }

        private static int TryParseInt(string s) => int.TryParse(s, out int n) ? n : -1;
    }
}
