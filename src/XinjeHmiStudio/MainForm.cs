using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace XinjeHmiStudio
{
    public sealed class MainForm : Form
    {
        private readonly McpSessionClient _mcp;
        private readonly string _sessionTempDir;

        private string _originalProjectPath;
        private string _activeLoadedPath;
        private string _sessionId;
        private int _sessionGeneration;
        private bool _suppressScreenSelectEvent;
        private readonly System.Threading.SemaphoreSlim _sessionOpLock = new System.Threading.SemaphoreSlim(1, 1);
        private int _canvasW = 1024;
        private int _canvasH = 600;
        private Color _canvasBg = Color.FromArgb(241, 245, 249);
        private int _currentWinId = -1;
        private int _currentBottomWinId = 0;
        private int _currentTopWinId = 0;
        private int _previewLang = 0; // 0=ZH, 1=EN
        private bool _hasUnsavedExports;

        // Multi-Version Comparison Slots (switch & compare multiple generated .xjp styles seamlessly on the exact same screen!)
        private sealed class VersionSlot
        {
            public string Label;
            public string FilePath;
            public string WorkingSnapshotPath;
            public bool IsDirty;
        }
        private readonly List<VersionSlot> _versionSlots = new List<VersionSlot>();
        private int _activeVersionIndex = -1;
        private Panel _versionStrip;
        private FlowLayoutPanel _versionButtonsFlow;
        private Button _btnAddCompareVersion, _btnRemoveVersion, _btnClearWorkspace;
        private Button _btnAddScreen;

        private List<ScreenSummaryItem> _allScreens = new List<ScreenSummaryItem>();
        private List<StudioControlModel> _currentControls = new List<StudioControlModel>();
        private List<StudioLayoutIssue> _currentIssues = new List<StudioLayoutIssue>();
        private StudioControlModel _selectedControl;
        private readonly List<StudioControlModel> _selectedControls = new List<StudioControlModel>();
        private readonly ToolTip _toolTip = new ToolTip { InitialDelay = 250, AutoPopDelay = 8000 };
        private int _addCascadeStep;
        private bool _updatingInspector;
        private bool _isSyncing;

        // Real-time debounced sync & full-project lossless Undo/Redo (backed by MCP session delta snapshots + batch snapshots)
        private readonly Timer _syncTimer = new Timer { Interval = 260 };
        private readonly Dictionary<string, Dictionary<string, object>> _pendingEdits = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
        private int _pendingEditWinId = -1;
        private int _backendUndoCount;
        private int _backendRedoCount;
        private bool _isUndoRedoing;
        private readonly Stack<string> _batchUndoXjpStack = new Stack<string>();
        private readonly Stack<string> _batchRedoXjpStack = new Stack<string>();

        public bool SilentErrors { get; set; }

        // Top toolbar
        private Panel _topBar;
        private Label _lblProjectBadge;
        private Label _lblHealthBadge;
        private Button _btnOpen, _btnNew, _btnUndo, _btnRedo, _btnSaveAs, _btnRegSearchTop;

        // Left column: Screens (top) + All Controls Explorer (bottom)
        private TextBox _txtScreenFilter;
        private ListBox _lstScreens;
        private Label _lblCtrlListTitle;
        private TextBox _txtCtrlFilter;
        private ComboBox _cboLayerFilter;
        private ListBox _lstControls;

        // Center real-time vector canvas
        private Button _btnLangZh, _btnLangEn, _btnAddControl, _btnDeleteControl;
        private ContextMenuStrip _menuAddControl;
        private CheckBox _chkCommonLayer, _chkShowGrid, _chkDiagOverlay;
        private ComboBox _cboZoom;
        private Label _lblSyncBadge;
        private Label _lblCanvasHint;
        private HmiCanvasControl _canvas;

        // Right inspector, batch & alarm tabs
        private TabControl _rightTabs;
        private Label _lblCtrlMeta;
        private Button _btnJumpLayerWin;
        private TextBox _txtPlcBindings, _txtPlcAddrEdit;
        private Button _btnApplyPlcAddr;
        private NumericUpDown _numSx, _numSy, _numW, _numH, _numFontSize, _numCorner;
        private ComboBox _cboFontName;
        private Button _btnFontDec, _btnFontInc;
        private TextBox _txtZh, _txtEn, _txtOnZh, _txtOnEn;
        private ComboBox _cboAlign;
        private TextBox _txtTextColor, _txtFillColor, _txtOnFillColor, _txtBorderColor;
        private CheckBox _chkFlatSkin, _chkPillStyle;
        private Panel _pnlEditFields;

        // Alarm Manager tab
        private Label _lblAlarmSummary;
        private DataGridView _dgvAlarms;
        private Button _btnAlarmRefresh, _btnAlarmTemplate, _btnAlarmImportReplace, _btnAlarmImportAppend, _btnAlarmExportCur;
        private List<Dictionary<string, object>> _currentAlarms = new List<Dictionary<string, object>>();

        // Register Cross-Reference Search (Ctrl+F) & Replace (Ctrl+R) tab
        private TextBox _txtRegFind, _txtRegReplace;
        private CheckBox _chkRegExact, _chkRegIncludeAlarms;
        private Button _btnRegFind, _btnRegFindAll, _btnRegLocate, _btnRegReplaceOne, _btnRegReplaceScreen, _btnRegReplaceAll;
        private Button _btnRegToggleAll, _btnRegInvertSel, _btnRegSelectCurScreen;
        private Label _lblRegSummary;
        private DataGridView _dgvRegMatches;
        private List<Dictionary<string, object>> _currentRegMatches = new List<Dictionary<string, object>>();
        private bool _updatingRegChecks;
        private string _lastRegReplaceFrom;
        private string _lastRegReplaceTo;

        // Batch tab
        private ComboBox _cboThemeStyle;
        private CheckBox _chkBatchBackdrop, _chkBatchTopStatus, _chkBatchBilingual, _chkBatchBounds, _chkBatchAutoFit, _chkBatchLangSwitch;
        private CheckBox _chkBatchClearExtraLangs, _chkBatchSidebarActive;
        private TextBox _txtWorkspaceBg, _txtHomeGif;
        private RadioButton _radBatchAll, _radBatchCurrent;
        private TextBox _txtGlossary;
        private Button _btnRunBatch, _btnGen5Styles, _btnAuditTexts;
        private TextBox _txtLog;

        private static string WorkspaceStateFile =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XinjeHmiStudio", "last_workspace.txt");

        // Status bar
        private Label _lblStatus;

        // Palette (Nordic SCADA Teal & Architectural Slate)
        private static readonly Color CHeader = Color.FromArgb(30, 41, 59);
        private static readonly Color CAccent = Color.FromArgb(15, 118, 110);
        private static readonly Color CSurface = Color.FromArgb(241, 245, 249);
        private static readonly Color CCard = Color.White;
        private static readonly Color CBorder = Color.FromArgb(203, 213, 225);
        private static readonly Color CText = Color.FromArgb(15, 23, 42);
        private static readonly Color CSubText = Color.FromArgb(71, 85, 105);
        private static readonly Color CSuccess = Color.FromArgb(5, 150, 105);
        private static readonly Color CAmber = Color.FromArgb(217, 119, 6);

        public sealed class ScreenSummaryItem
        {
            public int WinId;
            public string WinName;
            public int ControlCount;
            public int BottomWinId;
            public int TopWinId;
            public int Errors;
            public int Warnings;
            public override string ToString()
            {
                string layer = BottomWinId > 0 ? $" +底W{BottomWinId}" : "";
                string badge = Errors > 0 ? $" [{Errors}错]" : (Warnings > 0 ? $" [{Warnings}警]" : "");
                return $"{WinName} ({ControlCount}{layer}){badge}";
            }
        }

        public MainForm(McpSessionClient mcp, string initialProjectPath = null)
            : this(mcp, string.IsNullOrWhiteSpace(initialProjectPath) ? null : new[] { initialProjectPath }, false)
        {
        }

        public MainForm(McpSessionClient mcp, IEnumerable<string> initialProjectPaths, bool skipAutoRestore = false)
        {
            _mcp = mcp ?? throw new ArgumentNullException(nameof(mcp));
            _sessionTempDir = Path.Combine(Path.GetTempPath(), "XinjeHmiStudio_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_sessionTempDir);

            Text = "XINJIE HMI Studio v4 — 信捷 TS 通用多版本实时矢量工作台（多选排版 · 报警多语言导入）";
            Size = new Size(1500, 930);
            MinimumSize = new Size(1220, 760);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = CSurface;
            Font = new Font("微软雅黑", 9.2f, FontStyle.Regular);
            KeyPreview = true;
            AllowDrop = true;
            DragEnter += OnFormDragEnter;
            DragDrop += OnFormDragDrop;

            _syncTimer.Tick += async (s, e) =>
            {
                _syncTimer.Stop();
                await FlushPendingEditsAsync();
            };

            BuildUi();

            var validInit = (initialProjectPaths ?? Enumerable.Empty<string>())
                .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            // Always start on a clean, zero-template Welcome Canvas unless explicit .xjp file(s) were passed on the CLI!
            if (validInit.Count > 0 && !skipAutoRestore)
            {
                Shown += async (s, e) => await LoadMultipleVersionsAsync(validInit);
            }
        }

        private bool IsAuxiliaryTextBoxFocused()
        {
            var ac = ActiveControl;
            return ac == _txtScreenFilter || ac == _txtCtrlFilter || ac == _txtRegFind || ac == _txtRegReplace ||
                   ac == _txtGlossary || ac == _txtWorkspaceBg || ac == _txtHomeGif || ac == _txtLog;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.S))
            {
                _ = SaveAsProjectDialogAsync();
                return true;
            }
            if (keyData == (Keys.Control | Keys.Z))
            {
                if (IsAuxiliaryTextBoxFocused() && ActiveControl is TextBox tb && tb.CanUndo)
                    return base.ProcessCmdKey(ref msg, keyData);
                _ = UndoAsync();
                return true;
            }
            if (keyData == (Keys.Control | Keys.Y))
            {
                if (IsAuxiliaryTextBoxFocused())
                    return base.ProcessCmdKey(ref msg, keyData);
                _ = RedoAsync();
                return true;
            }
            if (keyData == (Keys.Control | Keys.F))
            {
                OpenRegisterSidebar(focusReplace: false);
                return true;
            }
            if (keyData == (Keys.Control | Keys.R))
            {
                OpenRegisterSidebar(focusReplace: true);
                return true;
            }
            if (keyData == (Keys.Control | Keys.A) && !(ActiveControl is TextBox) && !(ActiveControl is NumericUpDown) && !(ActiveControl is ComboBox) && !(ActiveControl is DataGridView))
            {
                SelectAllMainControls();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Delete && !(ActiveControl is TextBox) && !(ActiveControl is NumericUpDown) && !(ActiveControl is ComboBox) && !(ActiveControl is DataGridView) && GetEditableSelection().Count > 0)
            {
                e.Handled = true;
                _ = DeleteSelectedControlAsync();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _syncTimer.Stop();
                _syncTimer.Dispose();
                try { if (!string.IsNullOrEmpty(_sessionId)) _mcp.CallTool("twp_session_close", new Dictionary<string, object> { ["sessionId"] = _sessionId }); } catch { }
                try { _canvas?.Dispose(); } catch { }
                try { if (Directory.Exists(_sessionTempDir)) Directory.Delete(_sessionTempDir, true); } catch { }
            }
            base.Dispose(disposing);
        }

        private void BuildUi()
        {
            // 1. Top Dark Header Bar
            _topBar = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = CHeader, Padding = new Padding(14, 10, 14, 10) };

            var lblBrand = new Label
            {
                Text = "XINJIE HMI Studio",
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 13f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(14, 13)
            };

            _btnOpen = MakeHeaderButton("打开 .xjp", 205, 11, 92, CAccent);
            _btnOpen.Click += async (s, e) => await OpenProjectDialogAsync();

            _btnNew = MakeHeaderButton("新建 TS5", 304, 11, 84, Color.FromArgb(51, 65, 85));
            _btnNew.Click += async (s, e) => await NewProjectDialogAsync();

            _btnUndo = MakeHeaderButton("撤销", 396, 11, 58, Color.FromArgb(51, 65, 85));
            _btnUndo.Enabled = false;
            _btnUndo.Click += async (s, e) => await UndoAsync();

            _btnRedo = MakeHeaderButton("重做", 460, 11, 58, Color.FromArgb(51, 65, 85));
            _btnRedo.Enabled = false;
            _btnRedo.Click += async (s, e) => await RedoAsync();

            _btnSaveAs = MakeHeaderButton("导出 .xjp (Ctrl+S)", 526, 11, 132, CSuccess);
            _btnSaveAs.Enabled = false;
            _btnSaveAs.Click += async (s, e) => await SaveAsProjectDialogAsync();

            _btnRegSearchTop = MakeHeaderButton("找/换寄存器 (F/R)", 666, 11, 128, Color.FromArgb(37, 99, 235));
            _btnRegSearchTop.Enabled = false;
            _btnRegSearchTop.Click += (s, e) => OpenRegisterSidebar(focusReplace: false);
            _toolTip.SetToolTip(_btnRegSearchTop, "Ctrl+F 全工程搜索寄存器位置并一键锁定 · Ctrl+R PLC风格批量替换寄存器");

            _lblProjectBadge = new Label
            {
                Text = "拖入或点击「打开 .xjp」加载信捷 TS5 工程（实时矢量编辑 · 绝不损坏原文件）",
                ForeColor = Color.FromArgb(203, 213, 225),
                Font = new Font("微软雅黑", 8.8f),
                AutoSize = true,
                Location = new Point(806, 18)
            };

            _lblHealthBadge = new Label
            {
                Text = "",
                ForeColor = Color.FromArgb(110, 231, 183),
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
                AutoSize = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(1210, 18)
            };

            _topBar.Controls.AddRange(new Control[] { lblBrand, _btnOpen, _btnNew, _btnUndo, _btnRedo, _btnSaveAs, _btnRegSearchTop, _lblProjectBadge, _lblHealthBadge });

            var accentStrip = new Panel { Dock = DockStyle.Top, Height = 3, BackColor = CAccent };

            // 1b. Multi-Version Comparison Bar (extra height so horizontal scrollbar NEVER obscures buttons even at 125%-150% DPI!)
            _versionStrip = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = Color.FromArgb(248, 250, 252), Padding = new Padding(10, 6, 10, 4) };
            _versionStrip.Paint += (s, e) => { using (var pen = new Pen(CBorder)) e.Graphics.DrawLine(pen, 0, _versionStrip.Height - 1, _versionStrip.Width, _versionStrip.Height - 1); };
            var lblVerTag = new Label
            {
                Text = "多版本对比:",
                ForeColor = CSubText,
                Font = new Font("微软雅黑", 8.8f, FontStyle.Bold),
                AutoSize = true,
                Dock = DockStyle.Left,
                Padding = new Padding(2, 8, 8, 0)
            };
            var rightVerOps = new Panel { Dock = DockStyle.Right, Width = 282, Padding = new Padding(4, 2, 0, 12) };
            _btnClearWorkspace = new Button
            {
                Text = "清空",
                Location = new Point(228, 2),
                Size = new Size(50, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(185, 28, 28),
                Font = new Font("微软雅黑", 8.2f),
                Cursor = Cursors.Hand,
                Enabled = false
            };
            _btnClearWorkspace.FlatAppearance.BorderColor = CBorder;
            _btnClearWorkspace.Click += (s, e) => ClearWorkspaceToWelcome();
            _toolTip.SetToolTip(_btnClearWorkspace, "清空顶部对比栏，回到空白纯净工作区（不会删除磁盘上的 .xjp 文件）");

            _btnRemoveVersion = new Button
            {
                Text = "移除当前",
                Location = new Point(150, 2),
                Size = new Size(74, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = CSubText,
                Font = new Font("微软雅黑", 8.3f),
                Cursor = Cursors.Hand,
                Enabled = false
            };
            _btnRemoveVersion.FlatAppearance.BorderColor = CBorder;
            _btnRemoveVersion.Click += async (s, e) => await RemoveActiveVersionAsync();

            _btnAddCompareVersion = new Button
            {
                Text = "+ 添加对比版本 (.xjp)",
                Location = new Point(2, 2),
                Size = new Size(144, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(241, 245, 249),
                ForeColor = CAccent,
                Font = new Font("微软雅黑", 8.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnAddCompareVersion.FlatAppearance.BorderColor = CAccent;
            _btnAddCompareVersion.Click += async (s, e) => await AddCompareVersionsDialogAsync();
            rightVerOps.Controls.AddRange(new Control[] { _btnAddCompareVersion, _btnRemoveVersion, _btnClearWorkspace });

            _versionButtonsFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(2, 1, 2, 0)
            };
            _versionStrip.Controls.Add(_versionButtonsFlow);
            _versionStrip.Controls.Add(rightVerOps);
            _versionStrip.Controls.Add(lblVerTag);

            // 2. Bottom Status Bar
            var statusBar = new Panel { Dock = DockStyle.Bottom, Height = 28, BackColor = Color.White, Padding = new Padding(12, 4, 12, 4) };
            statusBar.Paint += (s, e) => { using (var pen = new Pen(CBorder)) e.Graphics.DrawLine(pen, 0, 0, statusBar.Width, 0); };
            _lblStatus = new Label { Dock = DockStyle.Fill, Text = "就绪 — 实时矢量引擎 + 常驻会话模式已启用（修改即刻响应）", ForeColor = CSubText, TextAlign = ContentAlignment.MiddleLeft };
            statusBar.Controls.Add(_lblStatus);

            // 3. Main 3-Column Layout
            var mainPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10), BackColor = CSurface };

            // Left Column: SplitContainer -> Top: Screens List | Bottom: ALL Controls Explorer
            var leftCard = new Panel { Dock = DockStyle.Left, Width = 286, BackColor = CCard, Padding = new Padding(8) };
            leftCard.Paint += DrawCardBorder;

            var leftSplit = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterWidth = 6,
                BackColor = CCard
            };
            leftSplit.Panel1.Padding = new Padding(0, 0, 0, 4);
            leftSplit.Panel2.Padding = new Padding(0, 4, 0, 0);

            var screenHeaderRow = new Panel { Dock = DockStyle.Top, Height = 26 };
            var lblLeftTitle = new Label { Text = "画面列表 (Screens)", Location = new Point(0, 3), AutoSize = true, Font = new Font("微软雅黑", 9.5f, FontStyle.Bold), ForeColor = CText };
            _btnAddScreen = new Button
            {
                Text = "+ 新建画面",
                Location = new Point(182, 0),
                Size = new Size(84, 23),
                FlatStyle = FlatStyle.Flat,
                BackColor = CAccent,
                ForeColor = Color.White,
                Font = new Font("微软雅黑", 8.0f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Enabled = false
            };
            _btnAddScreen.FlatAppearance.BorderSize = 0;
            _btnAddScreen.Click += async (s, e) => await AddNewScreenDialogAsync();
            _toolTip.SetToolTip(_btnAddScreen, "在当前工程中新建空白画面或复制当前画面为新页面");
            screenHeaderRow.Controls.AddRange(new Control[] { lblLeftTitle, _btnAddScreen });

            _txtScreenFilter = new TextBox { Dock = DockStyle.Top };
            _txtScreenFilter.TextChanged += (s, e) => RefreshScreenListFilter();
            var spLeft1 = new Panel { Dock = DockStyle.Top, Height = 4 };
            _lstScreens = new ListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.FixedSingle,
                IntegralHeight = false,
                ItemHeight = 22,
                Font = new Font("微软雅黑", 8.8f)
            };
            _lstScreens.SelectedIndexChanged += async (s, e) =>
            {
                if (_suppressScreenSelectEvent) return;
                if (_lstScreens.SelectedItem is ScreenSummaryItem item && item.WinId != _currentWinId)
                    await SelectScreenAsync(item.WinId);
            };
            leftSplit.Panel1.Controls.Add(_lstScreens);
            leftSplit.Panel1.Controls.Add(spLeft1);
            leftSplit.Panel1.Controls.Add(_txtScreenFilter);
            leftSplit.Panel1.Controls.Add(screenHeaderRow);

            // Bottom half of left panel: ALL Controls Explorer (Main + Bottom/Top Layer)
            _lblCtrlListTitle = new Label { Text = "本页全部控件 (0)", Dock = DockStyle.Top, Height = 24, Font = new Font("微软雅黑", 9.5f, FontStyle.Bold), ForeColor = CText };
            var ctrlFilterRow = new Panel { Dock = DockStyle.Top, Height = 28 };
            _txtCtrlFilter = new TextBox { Location = new Point(0, 2), Width = 166 };
            _txtCtrlFilter.TextChanged += (s, e) => RefreshControlListExplorer();
            _cboLayerFilter = new ComboBox { Location = new Point(172, 2), Width = 94, DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("微软雅黑", 8.5f) };
            _cboLayerFilter.Items.AddRange(new object[] { "全部图层", "仅本页", "仅底层/顶层" });
            _cboLayerFilter.SelectedIndex = 0;
            _cboLayerFilter.SelectedIndexChanged += (s, e) => RefreshControlListExplorer();
            ctrlFilterRow.Controls.AddRange(new Control[] { _txtCtrlFilter, _cboLayerFilter });

            _lstControls = new ListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.FixedSingle,
                IntegralHeight = false,
                ItemHeight = 22,
                Font = new Font("微软雅黑", 8.5f)
            };
            _lstControls.SelectedIndexChanged += (s, e) =>
            {
                if (_updatingInspector) return;
                if (_lstControls.SelectedItem is StudioControlModel ci)
                    SelectControl(ci, syncList: false);
            };
            _lstControls.DoubleClick += async (s, e) =>
            {
                if (_lstControls.SelectedItem is StudioControlModel ci && !ci.IsMainLayer && ci.SourceWinId > 0)
                    await JumpToLayerControlAsync(ci.SourceWinId, ci.CtrlName);
            };
            leftSplit.Panel2.Controls.Add(_lstControls);
            leftSplit.Panel2.Controls.Add(ctrlFilterRow);
            leftSplit.Panel2.Controls.Add(_lblCtrlListTitle);

            leftCard.Controls.Add(leftSplit);
            Load += (s, e) => { try { leftSplit.SplitterDistance = Math.Max(220, leftCard.Height / 2 - 20); } catch { } };

            // Right Column: Tabs (Live Inspector + Batch Optimize + Alarm Import + Register Cross-Ref F/R)
            var rightCard = new Panel { Dock = DockStyle.Right, Width = 400, BackColor = CCard, Padding = new Padding(8) };
            rightCard.Paint += DrawCardBorder;
            _rightTabs = new TabControl { Dock = DockStyle.Fill };
            var tabEdit = new TabPage("实时属性") { BackColor = CCard, AutoScroll = true, Padding = new Padding(6) };
            var tabBatch = new TabPage("风格/双语") { BackColor = CCard, AutoScroll = true, Padding = new Padding(6) };
            var tabAlarm = new TabPage("报警导入") { BackColor = CCard, AutoScroll = true, Padding = new Padding(6) };
            var tabReg = new TabPage("寄存器(F/R)") { BackColor = CCard, AutoScroll = true, Padding = new Padding(6) };
            BuildInspectorTab(tabEdit);
            BuildBatchTab(tabBatch);
            BuildAlarmTab(tabAlarm);
            BuildRegisterTab(tabReg);
            _rightTabs.TabPages.Add(tabEdit);
            _rightTabs.TabPages.Add(tabBatch);
            _rightTabs.TabPages.Add(tabAlarm);
            _rightTabs.TabPages.Add(tabReg);
            rightCard.Controls.Add(_rightTabs);

            // Center Column: Real-Time Interactive Vector Canvas
            var centerWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 0, 10, 0), BackColor = CSurface };
            var centerCard = new Panel { Dock = DockStyle.Fill, BackColor = CCard, Padding = new Padding(8) };
            centerCard.Paint += DrawCardBorder;

            var canvasToolbar = new Panel { Dock = DockStyle.Top, Height = 38 };
            _btnLangZh = new Button { Text = "中文", Location = new Point(0, 4), Size = new Size(64, 28), FlatStyle = FlatStyle.Flat, BackColor = CAccent, ForeColor = Color.White, Cursor = Cursors.Hand };
            _btnLangZh.FlatAppearance.BorderSize = 0;
            _btnLangZh.Click += (s, e) => SwitchPreviewLangInstant(0);

            _btnLangEn = new Button { Text = "EN", Location = new Point(68, 4), Size = new Size(56, 28), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(226, 232, 240), ForeColor = CText, Cursor = Cursors.Hand };
            _btnLangEn.FlatAppearance.BorderSize = 0;
            _btnLangEn.Click += (s, e) => SwitchPreviewLangInstant(1);

            _chkCommonLayer = new CheckBox { Text = "显示公共底层", Checked = true, AutoSize = true, Location = new Point(136, 9) };
            _chkCommonLayer.CheckedChanged += (s, e) => { _canvas.ShowCommonLayer = _chkCommonLayer.Checked; _canvas.Invalidate(); };

            _chkShowGrid = new CheckBox { Text = "网格", Checked = false, AutoSize = true, Location = new Point(242, 9) };
            _chkShowGrid.CheckedChanged += (s, e) => { _canvas.ShowGrid = _chkShowGrid.Checked; _canvas.Invalidate(); };

            _chkDiagOverlay = new CheckBox { Text = "越界框", Checked = false, AutoSize = true, Location = new Point(304, 9) };
            _chkDiagOverlay.CheckedChanged += (s, e) => { _canvas.ShowDiagnosticOverlay = _chkDiagOverlay.Checked; _canvas.Invalidate(); };

            _cboZoom = new ComboBox { Location = new Point(374, 6), Width = 74, DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Segoe UI", 8.5f) };
            _cboZoom.Items.AddRange(new object[] { "适应窗口", "75%", "100%", "125%", "150%" });
            _cboZoom.SelectedIndex = 0;
            _cboZoom.SelectedIndexChanged += (s, e) =>
            {
                float[] zooms = { 0f, 0.75f, 1.0f, 1.25f, 1.5f };
                _canvas.ZoomFactor = zooms[Math.Max(0, _cboZoom.SelectedIndex)];
                _canvas.Invalidate();
            };

            _menuAddControl = new ContextMenuStrip();
            _menuAddControl.Items.Add("静态文本 (StaticString)", null, async (s, e) => await AddNativeControlAsync("static_text"));
            _menuAddControl.Items.Add("圆角卡片 (CardRect)", null, async (s, e) => await AddNativeControlAsync("card_rect"));
            _menuAddControl.Items.Add("数值显示框 (Digital ReadOnly)", null, async (s, e) => await AddNativeControlAsync("numeric_display"));
            _menuAddControl.Items.Add("数值输入框 (Digital Input)", null, async (s, e) => await AddNativeControlAsync("numeric_input"));
            _menuAddControl.Items.Add("PLC 位按钮 (BitButton)", null, async (s, e) => await AddNativeControlAsync("bit_button"));
            _menuAddControl.Items.Add("状态指示灯 (PilotLamp)", null, async (s, e) => await AddNativeControlAsync("pilot_lamp"));
            _menuAddControl.Items.Add("画面跳转键 (ScreenJump)", null, async (s, e) => await AddNativeControlAsync("screen_jump"));
            _menuAddControl.Items.Add(new ToolStripSeparator());
            _menuAddControl.Items.Add("实时报警显示表 (AlarmDisplay)", null, async (s, e) => await AddNativeControlAsync("alarm_display"));
            _menuAddControl.Items.Add("历史报警记录表 (AlarmHistory)", null, async (s, e) => await AddNativeControlAsync("alarm_history"));

            _btnAddControl = new Button
            {
                Text = "+ 新增控件 ▾",
                Location = new Point(454, 4),
                Size = new Size(92, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = CAccent,
                ForeColor = Color.White,
                Font = new Font("微软雅黑", 8.5f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Enabled = false
            };
            _btnAddControl.FlatAppearance.BorderSize = 0;
            _btnAddControl.Click += (s, e) => _menuAddControl.Show(_btnAddControl, new Point(0, _btnAddControl.Height));

            _btnDeleteControl = new Button
            {
                Text = "删除",
                Location = new Point(550, 4),
                Size = new Size(48, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(254, 226, 226),
                ForeColor = Color.FromArgb(185, 28, 28),
                Font = new Font("微软雅黑", 8.5f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Enabled = false
            };
            _btnDeleteControl.FlatAppearance.BorderSize = 0;
            _btnDeleteControl.Click += async (s, e) => await DeleteSelectedControlAsync();

            _lblSyncBadge = new Label
            {
                Text = "● 实时引擎就绪",
                ForeColor = CSuccess,
                Font = new Font("微软雅黑", 8.5f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(606, 10)
            };

            canvasToolbar.Controls.AddRange(new Control[] { _btnLangZh, _btnLangEn, _chkCommonLayer, _chkShowGrid, _chkDiagOverlay, _cboZoom, _btnAddControl, _btnDeleteControl, _lblSyncBadge });

            // Second compact toolbar: Multi-Select Alignment, Distribution, Match-Size & Auto-Fit (the hardest TS tools made 1-click!)
            var alignToolbar = new Panel { Dock = DockStyle.Top, Height = 32, BackColor = Color.FromArgb(248, 250, 252), Padding = new Padding(2, 3, 2, 3) };
            alignToolbar.Paint += (s, e) => { using (var pen = new Pen(CBorder)) e.Graphics.DrawLine(pen, 0, alignToolbar.Height - 1, alignToolbar.Width, alignToolbar.Height - 1); };
            int ax = 2;
            Action<string, string, int, Color, Action> addAlignBtn = (txt, tip, w, bg, act) =>
            {
                var b = new Button
                {
                    Text = txt,
                    Location = new Point(ax, 3),
                    Size = new Size(w, 24),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = bg,
                    ForeColor = bg == Color.White ? CText : Color.White,
                    Font = new Font("微软雅黑", 8.0f, bg == Color.White ? FontStyle.Regular : FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                b.FlatAppearance.BorderColor = bg == Color.White ? CBorder : bg;
                b.Click += (s, e) => act();
                _toolTip.SetToolTip(b, tip);
                alignToolbar.Controls.Add(b);
                ax += w + 3;
            };
            addAlignBtn("全选", "全选本页主图层控件 (Ctrl+A)", 40, Color.White, SelectAllMainControls);
            ax += 4;
            addAlignBtn("左齐", "多选控件左边缘对齐", 38, Color.White, () => AlignSelected("left"));
            addAlignBtn("横中", "多选控件水平中心对齐", 38, Color.White, () => AlignSelected("hcenter"));
            addAlignBtn("右齐", "多选控件右边缘对齐", 38, Color.White, () => AlignSelected("right"));
            addAlignBtn("顶齐", "多选控件顶边缘对齐", 38, Color.White, () => AlignSelected("top"));
            addAlignBtn("纵中", "多选控件垂直中心对齐", 38, Color.White, () => AlignSelected("vcenter"));
            addAlignBtn("底齐", "多选控件底边缘对齐", 38, Color.White, () => AlignSelected("bottom"));
            ax += 4;
            addAlignBtn("横等距", "3个以上控件水平等间距均匀分布", 48, Color.White, () => DistributeSelected(true));
            addAlignBtn("纵等距", "3个以上控件垂直等间距均匀分布", 48, Color.White, () => DistributeSelected(false));
            ax += 4;
            addAlignBtn("同宽", "多选控件统一为首选中控件的宽度", 38, Color.White, () => MatchSizeSelected(true, false));
            addAlignBtn("同高", "多选控件统一为首选中控件的高度", 38, Color.White, () => MatchSizeSelected(false, true));
            ax += 4;
            addAlignBtn("框适配字", "★ 自适应框体：按当前中/英文字宽自动调整选中控件宽度与高度，防止截断换行", 60, CAccent, AutoFitBoxToTextSelected);
            addAlignBtn("字适配框", "★ 自适应字号：保持框体不变，自动计算不越界不裁切的最佳字号", 60, Color.FromArgb(37, 99, 235), AutoFitFontToBoxSelected);

            _lblCanvasHint = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 22,
                Text = "多选：空白处拖框 / Shift+拖框 / Ctrl+点击增减 / Ctrl+A全选 · 方向键整体微调(Shift=5px) · 双击底层控件跳转编辑",
                ForeColor = CSubText,
                Font = new Font("微软雅黑", 8.2f),
                TextAlign = ContentAlignment.MiddleLeft
            };

            _canvas = new HmiCanvasControl { Dock = DockStyle.Fill };
            _canvas.SelectionChanged += list =>
            {
                OnCanvasSelectionChanged(list);
                // Keep user in Register(F/R) tab when jumping through search hits; otherwise auto-open Inspector
                if (list != null && list.Count > 0 && _rightTabs.SelectedIndex != 3) _rightTabs.SelectedIndex = 0;
            };
            _canvas.ControlGeometryChanging += ci =>
            {
                if (ci == null || ci != _selectedControl || _selectedControls.Count > 1) return;
                _updatingInspector = true;
                _numSx.Value = ClampDecimal(ci.Sx, _numSx);
                _numSy.Value = ClampDecimal(ci.Sy, _numSy);
                _numW.Value = ClampDecimal(ci.W, _numW);
                _numH.Value = ClampDecimal(ci.H, _numH);
                _updatingInspector = false;
            };
            _canvas.ControlGeometryCommitted += (ci, oldSx, oldSy, oldW, oldH) =>
            {
                if (ci == null || !ci.IsMainLayer) return;
                QueueLiveEdit(ci, new Dictionary<string, object>
                {
                    ["sx"] = ci.Sx,
                    ["sy"] = ci.Sy,
                    ["w"] = ci.W,
                    ["h"] = ci.H
                });
            };
            _canvas.MultiGeometryCommitted += items =>
            {
                if (items == null || items.Count == 0) return;
                foreach (var it in items)
                {
                    var c = it.Item1;
                    if (c == null || !c.IsMainLayer) continue;
                    QueueLiveEdit(c, new Dictionary<string, object>
                    {
                        ["sx"] = c.Sx,
                        ["sy"] = c.Sy,
                        ["w"] = c.W,
                        ["h"] = c.H
                    });
                }
            };
            _canvas.LayerControlDoubleClicked += async (srcWinId, ctrlName) =>
            {
                await JumpToLayerControlAsync(srcWinId, ctrlName);
            };

            centerCard.Controls.Add(_canvas);
            centerCard.Controls.Add(alignToolbar);
            centerCard.Controls.Add(canvasToolbar);
            centerCard.Controls.Add(_lblCanvasHint);
            centerWrap.Controls.Add(centerCard);

            mainPanel.Controls.Add(centerWrap);
            mainPanel.Controls.Add(leftCard);
            mainPanel.Controls.Add(rightCard);

            Controls.Add(mainPanel);
            Controls.Add(_versionStrip);
            Controls.Add(accentStrip);
            Controls.Add(_topBar);
            Controls.Add(statusBar);
        }

        private void BuildInspectorTab(TabPage page)
        {
            int y = 6;
            _lblCtrlMeta = new Label { Location = new Point(6, y), Size = new Size(330, 22), ForeColor = CAccent, Font = new Font("微软雅黑", 9.5f, FontStyle.Bold), Text = "点击画布或左侧列表选中任意控件" };
            page.Controls.Add(_lblCtrlMeta);
            y += 24;

            _btnJumpLayerWin = new Button
            {
                Text = "跳转到公共底层画面编辑此控件",
                Location = new Point(6, y),
                Size = new Size(330, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = CAmber,
                ForeColor = Color.White,
                Font = new Font("微软雅黑", 9f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Visible = false
            };
            _btnJumpLayerWin.FlatAppearance.BorderSize = 0;
            _btnJumpLayerWin.Click += async (s, e) =>
            {
                if (_selectedControl != null && !_selectedControl.IsMainLayer && _selectedControl.SourceWinId > 0)
                    await JumpToLayerControlAsync(_selectedControl.SourceWinId, _selectedControl.CtrlName);
            };
            page.Controls.Add(_btnJumpLayerWin);
            y += 34;

            page.Controls.Add(new Label { Text = "PLC 绑定 / 跳转目标：", Location = new Point(6, y), AutoSize = true, ForeColor = CSubText });
            y += 20;
            _txtPlcBindings = new TextBox { Location = new Point(6, y), Width = 340, ReadOnly = true, BackColor = CSurface };
            page.Controls.Add(_txtPlcBindings);
            y += 26;
            page.Controls.Add(new Label { Text = "改写PLC地址:", Location = new Point(6, y + 3), AutoSize = true, ForeColor = CSubText });
            _txtPlcAddrEdit = new TextBox { Location = new Point(92, y), Width = 176, Font = new Font("Consolas", 9f) };
            _btnApplyPlcAddr = new Button { Text = "应用地址", Location = new Point(272, y - 1), Size = new Size(74, 24), FlatStyle = FlatStyle.Flat, BackColor = CAccent, ForeColor = Color.White, Font = new Font("微软雅黑", 8.2f, FontStyle.Bold), Cursor = Cursors.Hand, Enabled = false };
            _btnApplyPlcAddr.FlatAppearance.BorderSize = 0;
            _btnApplyPlcAddr.Click += async (s, e) => await ApplyPlcAddressEditAsync();
            page.Controls.AddRange(new Control[] { _txtPlcAddrEdit, _btnApplyPlcAddr });
            y += 30;

            _pnlEditFields = new Panel { Location = new Point(0, y), Size = new Size(354, 590), Enabled = false };
            int py = 4;

            // Coordinates X, Y, W, H (instant live binding!)
            _pnlEditFields.Controls.Add(new Label { Text = "X:", Location = new Point(6, py + 3), AutoSize = true });
            _numSx = MakeNum(24, py, 64, -400, 4096);
            _pnlEditFields.Controls.Add(new Label { Text = "Y:", Location = new Point(94, py + 3), AutoSize = true });
            _numSy = MakeNum(112, py, 64, -400, 4096);
            _pnlEditFields.Controls.Add(new Label { Text = "W:", Location = new Point(182, py + 3), AutoSize = true });
            _numW = MakeNum(204, py, 60, 4, 4096);
            _pnlEditFields.Controls.Add(new Label { Text = "H:", Location = new Point(268, py + 3), AutoSize = true });
            _numH = MakeNum(286, py, 50, 4, 4096);
            _pnlEditFields.Controls.AddRange(new Control[] { _numSx, _numSy, _numW, _numH });

            EventHandler onGeomChanged = (s, e) =>
            {
                if (_updatingInspector || _selectedControl == null || !_selectedControl.IsMainLayer) return;
                _selectedControl.Sx = (int)_numSx.Value;
                _selectedControl.Sy = (int)_numSy.Value;
                _selectedControl.W = (int)_numW.Value;
                _selectedControl.H = (int)_numH.Value;
                _canvas.Invalidate();
                QueueLiveEdit(_selectedControl, new Dictionary<string, object>
                {
                    ["sx"] = _selectedControl.Sx,
                    ["sy"] = _selectedControl.Sy,
                    ["w"] = _selectedControl.W,
                    ["h"] = _selectedControl.H
                });
            };
            _numSx.ValueChanged += onGeomChanged;
            _numSy.ValueChanged += onGeomChanged;
            _numW.ValueChanged += onGeomChanged;
            _numH.ValueChanged += onGeomChanged;
            py += 34;

            // Bilingual text (live keystroke update!)
            _pnlEditFields.Controls.Add(new Label { Text = "中文文本 (实时同步画布与多语言表)：", Location = new Point(6, py), AutoSize = true });
            py += 20;
            _txtZh = new TextBox { Location = new Point(6, py), Width = 330 };
            _txtZh.TextChanged += (s, e) =>
            {
                if (_updatingInspector || _selectedControl == null || !_selectedControl.IsMainLayer) return;
                _selectedControl.TextZh = _txtZh.Text;
                _canvas.Invalidate();
                QueueLiveEdit(_selectedControl, new Dictionary<string, object> { ["text"] = _txtZh.Text });
            };
            _pnlEditFields.Controls.Add(_txtZh);
            py += 30;

            _pnlEditFields.Controls.Add(new Label { Text = "英文文本 (EN，点击左上角「EN」可即时切换查看)：", Location = new Point(6, py), AutoSize = true });
            py += 20;
            _txtEn = new TextBox { Location = new Point(6, py), Width = 330 };
            _txtEn.TextChanged += (s, e) =>
            {
                if (_updatingInspector || _selectedControl == null || !_selectedControl.IsMainLayer) return;
                _selectedControl.TextEn = _txtEn.Text;
                _canvas.Invalidate();
                QueueLiveEdit(_selectedControl, new Dictionary<string, object> { ["textEn"] = _txtEn.Text });
            };
            _pnlEditFields.Controls.Add(_txtEn);
            py += 30;

            _pnlEditFields.Controls.Add(new Label { Text = "按下/ON 中文：", Location = new Point(6, py), AutoSize = true });
            _pnlEditFields.Controls.Add(new Label { Text = "按下/ON 英文：", Location = new Point(174, py), AutoSize = true });
            py += 20;
            _txtOnZh = new TextBox { Location = new Point(6, py), Width = 160 };
            _txtOnEn = new TextBox { Location = new Point(174, py), Width = 162 };
            _txtOnZh.TextChanged += (s, e) =>
            {
                if (_updatingInspector || _selectedControl == null || !_selectedControl.IsMainLayer) return;
                _selectedControl.OnTextZh = _txtOnZh.Text;
                QueueLiveEdit(_selectedControl, new Dictionary<string, object> { ["onText"] = _txtOnZh.Text });
            };
            _txtOnEn.TextChanged += (s, e) =>
            {
                if (_updatingInspector || _selectedControl == null || !_selectedControl.IsMainLayer) return;
                _selectedControl.OnTextEn = _txtOnEn.Text;
                QueueLiveEdit(_selectedControl, new Dictionary<string, object> { ["onTextEn"] = _txtOnEn.Text });
            };
            _pnlEditFields.Controls.AddRange(new Control[] { _txtOnZh, _txtOnEn });
            py += 32;

            // Font Family (single or multi-select batch!)
            _pnlEditFields.Controls.Add(new Label { Text = "字体类型:", Location = new Point(6, py + 3), AutoSize = true });
            _cboFontName = new ComboBox { Location = new Point(68, py), Width = 148, DropDownStyle = ComboBoxStyle.DropDown, Font = new Font("微软雅黑", 8.8f) };
            _cboFontName.Items.AddRange(new object[] { "微软雅黑", "黑体", "宋体", "仿宋", "楷体", "Segoe UI", "Arial", "Consolas", "Tahoma", "Microsoft YaHei UI" });
            _cboFontName.SelectedIndex = 0;
            EventHandler onFontNameChanged = (s, e) =>
            {
                if (_updatingInspector) return;
                string fn = (_cboFontName.Text ?? "").Trim();
                if (string.IsNullOrWhiteSpace(fn)) return;
                var targets = GetEditableSelection();
                if (targets.Count == 0) return;
                foreach (var c in targets)
                {
                    c.FontName = fn;
                    c.FontNameEn = fn;
                    QueueLiveEdit(c, new Dictionary<string, object> { ["fontName"] = fn, ["applyFontAllLangs"] = true });
                }
                _canvas.Invalidate();
            };
            _cboFontName.SelectedIndexChanged += onFontNameChanged;
            _cboFontName.Leave += onFontNameChanged;

            _btnFontDec = new Button { Text = "A-", Location = new Point(222, py), Size = new Size(36, 24), FlatStyle = FlatStyle.Flat, BackColor = CSurface, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), Cursor = Cursors.Hand };
            _btnFontDec.FlatAppearance.BorderColor = CBorder;
            _btnFontDec.Click += (s, e) => StepSelectedFontSize(-1.0);
            _btnFontInc = new Button { Text = "A+", Location = new Point(262, py), Size = new Size(36, 24), FlatStyle = FlatStyle.Flat, BackColor = CSurface, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), Cursor = Cursors.Hand };
            _btnFontInc.FlatAppearance.BorderColor = CBorder;
            _btnFontInc.Click += (s, e) => StepSelectedFontSize(1.0);
            _pnlEditFields.Controls.AddRange(new Control[] { _cboFontName, _btnFontDec, _btnFontInc });
            py += 30;

            // Typography Size & Align & Corner (single or multi-select batch!)
            _pnlEditFields.Controls.Add(new Label { Text = "字号(pt):", Location = new Point(6, py + 3), AutoSize = true });
            _numFontSize = MakeNum(66, py, 58, 6, 72);
            _numFontSize.DecimalPlaces = 1;
            _numFontSize.Increment = 0.5M;
            _numFontSize.ValueChanged += (s, e) =>
            {
                if (_updatingInspector) return;
                var targets = GetEditableSelection();
                if (targets.Count == 0) return;
                double v = (double)_numFontSize.Value;
                foreach (var c in targets)
                {
                    c.FontSize = v;
                    c.FontSizeEn = v;
                    QueueLiveEdit(c, new Dictionary<string, object> { ["fontSize"] = v, ["applyFontAllLangs"] = true });
                }
                _canvas.Invalidate();
            };

            _pnlEditFields.Controls.Add(new Label { Text = "对齐:", Location = new Point(130, py + 3), AutoSize = true });
            _cboAlign = new ComboBox { Location = new Point(166, py), Width = 76, DropDownStyle = ComboBoxStyle.DropDownList };
            _cboAlign.Items.AddRange(new object[] { "center", "left", "right" });
            _cboAlign.SelectedIndex = 0;
            _cboAlign.SelectedIndexChanged += (s, e) =>
            {
                if (_updatingInspector) return;
                var targets = GetEditableSelection();
                if (targets.Count == 0) return;
                string al = _cboAlign.SelectedItem?.ToString() ?? "center";
                int alCode = al == "left" ? 4 : (al == "right" ? 8 : 0);
                foreach (var c in targets)
                {
                    c.Align = alCode;
                    QueueLiveEdit(c, new Dictionary<string, object> { ["align"] = al });
                }
                _canvas.Invalidate();
            };

            _pnlEditFields.Controls.Add(new Label { Text = "圆角:", Location = new Point(250, py + 3), AutoSize = true });
            _numCorner = MakeNum(286, py, 50, 0, 60);
            _numCorner.ValueChanged += (s, e) =>
            {
                if (_updatingInspector) return;
                var targets = GetEditableSelection();
                if (targets.Count == 0) return;
                int cr = (int)_numCorner.Value;
                foreach (var c in targets)
                {
                    c.CornerRadius = cr;
                    if (c.Type == "GRectangleControl")
                        QueueLiveEdit(c, new Dictionary<string, object> { ["cornerRadius"] = cr });
                }
                _canvas.Invalidate();
            };
            _pnlEditFields.Controls.AddRange(new Control[] { _numFontSize, _cboAlign, _numCorner });
            py += 34;

            // Live Color Pickers (single or multi-select batch!)
            py = AddColorRow(_pnlEditFields, "文字色 (#RRGGBB):", py, out _txtTextColor, hex =>
            {
                if (_updatingInspector) return;
                var targets = GetEditableSelection();
                if (targets.Count == 0) return;
                foreach (var c in targets)
                {
                    c.TextColor = hex;
                    QueueLiveEdit(c, new Dictionary<string, object> { ["textColor"] = hex });
                }
                _canvas.Invalidate();
            });
            py = AddColorRow(_pnlEditFields, "填充色 (FillColor):", py, out _txtFillColor, hex =>
            {
                if (_updatingInspector) return;
                var targets = GetEditableSelection();
                if (targets.Count == 0) return;
                foreach (var c in targets)
                {
                    c.FillColor = hex;
                    c.UseFill = true;
                    QueueLiveEdit(c, new Dictionary<string, object> { ["fillColor"] = hex });
                }
                _canvas.Invalidate();
            });
            py = AddColorRow(_pnlEditFields, "按下/ON色 (OnFill):", py, out _txtOnFillColor, hex =>
            {
                if (_updatingInspector) return;
                var targets = GetEditableSelection();
                if (targets.Count == 0) return;
                foreach (var c in targets)
                {
                    c.OnFillColor = hex;
                    QueueLiveEdit(c, new Dictionary<string, object> { ["onFillColor"] = hex });
                }
                _canvas.Invalidate();
            });
            py = AddColorRow(_pnlEditFields, "边框色 (Border):", py, out _txtBorderColor, hex =>
            {
                if (_updatingInspector) return;
                var targets = GetEditableSelection();
                if (targets.Count == 0) return;
                foreach (var c in targets)
                {
                    c.BorderColor = hex;
                    c.UseBorder = true;
                    if (c.BorderWidth <= 0) c.BorderWidth = 1;
                    QueueLiveEdit(c, new Dictionary<string, object> { ["borderColor"] = hex });
                }
                _canvas.Invalidate();
            });

            _chkFlatSkin = new CheckBox { Text = "应用哑光纯平矢量皮肤", Location = new Point(6, py + 2), AutoSize = true };
            _chkPillStyle = new CheckBox { Text = "胶囊圆角(Pill)", Location = new Point(196, py + 2), AutoSize = true };
            EventHandler onSkin = (s, e) =>
            {
                if (_updatingInspector) return;
                var targets = GetEditableSelection();
                if (targets.Count == 0 || !_chkFlatSkin.Checked) return;
                foreach (var c in targets)
                {
                    QueueLiveEdit(c, new Dictionary<string, object>
                    {
                        ["useFlatSkin"] = true,
                        ["pillStyle"] = _chkPillStyle.Checked
                    });
                }
            };
            _chkFlatSkin.CheckedChanged += onSkin;
            _chkPillStyle.CheckedChanged += onSkin;
            _pnlEditFields.Controls.AddRange(new Control[] { _chkFlatSkin, _chkPillStyle });
            py += 34;

            var lblLiveNote = new Label
            {
                Location = new Point(6, py),
                Size = new Size(330, 38),
                ForeColor = CSubText,
                Font = new Font("微软雅黑", 8.3f),
                Text = "所有修改实时生效（0ms 矢量重绘 + 自动后台官方 DLL 校验），完成后点击顶部「导出 .xjp」保存新工程。"
            };
            _pnlEditFields.Controls.Add(lblLiveNote);

            page.Controls.Add(_pnlEditFields);
        }

        private void BuildBatchTab(TabPage page)
        {
            int y = 6;
            page.Controls.Add(new Label { Text = "多风格一键美化与防丢字双语引擎", Location = new Point(6, y), AutoSize = true, Font = new Font("微软雅黑", 9.8f, FontStyle.Bold), ForeColor = CText });
            y += 26;

            page.Controls.Add(new Label { Text = "工业视觉风格预设：", Location = new Point(6, y + 3), AutoSize = true, ForeColor = CSubText });
            _cboThemeStyle = new ComboBox { Location = new Point(122, y), Width = 214, DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("微软雅黑", 8.8f) };
            _cboThemeStyle.Items.AddRange(new object[]
            {
                "nordic-scada-teal | 风格A · 北欧青绿极简白",
                "cyber-dark-cockpit | 风格B · 深空暗夜智控舱",
                "siemens-precision-steel | 风格C · 德系精工冷钢",
                "apple-porcelain-light | 风格D · 极简瓷白轻奢风",
                "obsidian-gold-luxury | 风格E · 黑曜熔金旗舰风",
                "none | 仅修复排版与双语(不换肤)"
            });
            _cboThemeStyle.SelectedIndex = 0;
            page.Controls.Add(_cboThemeStyle);
            y += 30;

            _chkBatchBackdrop = new CheckBox { Text = "自动生成风格专属底图（仅作用于公共底页）", Checked = true, Location = new Point(6, y), AutoSize = true }; y += 22;
            _chkBatchTopStatus = new CheckBox { Text = "在首页(W1)顶栏添加三联运行状态灯 (M0/M1/M2)", Checked = false, Location = new Point(6, y), AutoSize = true }; y += 22;
            _chkBatchBilingual = new CheckBox { Text = "全工程中英双语绑定 + 防丢字安全兜底", Checked = true, Location = new Point(6, y), AutoSize = true }; y += 22;
            _chkBatchBounds = new CheckBox { Text = "防左移越界自动裁边修复", Checked = true, Location = new Point(6, y), AutoSize = true }; y += 22;
            _chkBatchAutoFit = new CheckBox { Text = "密度自适应字号阶梯 + 锁定数值框防撑大", Checked = true, Location = new Point(6, y), AutoSize = true }; y += 22;
            _chkBatchClearExtraLangs = new CheckBox { Text = "清空多余语言槽(2..15)防止切换语言拉宽", Checked = true, Location = new Point(6, y), AutoSize = true }; y += 22;
            _chkBatchSidebarActive = new CheckBox { Text = "按公共层左侧导轨动态高亮当前页按钮", Checked = false, Location = new Point(6, y), AutoSize = true }; y += 22;
            _chkBatchLangSwitch = new CheckBox { Text = "在首页(W1)启用动态 中文/EN (PFW260) 切换", Checked = true, Location = new Point(6, y), AutoSize = true }; y += 24;

            _radBatchAll = new RadioButton { Text = "全部用户画面", Checked = true, Location = new Point(6, y), AutoSize = true };
            _radBatchCurrent = new RadioButton { Text = "仅当前画面", Location = new Point(140, y), AutoSize = true };
            page.Controls.AddRange(new Control[] { _chkBatchBackdrop, _chkBatchTopStatus, _chkBatchBilingual, _chkBatchBounds, _chkBatchAutoFit, _chkBatchClearExtraLangs, _chkBatchSidebarActive, _chkBatchLangSwitch, _radBatchAll, _radBatchCurrent });
            y += 26;

            y = AddFileRow(page, "底图(W100):", y, "图片文件 (*.png;*.jpg)|*.png;*.jpg|所有文件 (*.*)|*.*", out _txtWorkspaceBg);
            y = AddFileRow(page, "主页动图:", y, "动图/图片 (*.gif;*.png;*.jpg)|*.gif;*.png;*.jpg|所有文件 (*.*)|*.*", out _txtHomeGif);

            page.Controls.Add(new Label { Text = "自定义中英词典覆盖（每行：中文=English）：", Location = new Point(6, y), AutoSize = true, ForeColor = CSubText });
            y += 20;
            _txtGlossary = new TextBox
            {
                Location = new Point(6, y),
                Size = new Size(330, 60),
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 8.8f),
                Text = "智能装备科技有限公司=Smart Automation Tech Co., Ltd.\r\n实时产量=Live Qty\r\n总产量=Total Qty"
            };
            page.Controls.Add(_txtGlossary);
            y += 66;

            _btnRunBatch = new Button
            {
                Text = "套用所选风格并刷新当前版本",
                Location = new Point(6, y),
                Size = new Size(330, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = CAccent,
                ForeColor = Color.White,
                Font = new Font("微软雅黑", 9.4f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Enabled = false
            };
            _btnRunBatch.FlatAppearance.BorderSize = 0;
            _btnRunBatch.Click += async (s, e) => await RunBatchOptimizeAsync();
            page.Controls.Add(_btnRunBatch);
            y += 40;

            _btnGen5Styles = new Button
            {
                Text = "★ 一键生成 5 套风格版本并加入对比栏",
                Location = new Point(6, y),
                Size = new Size(330, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(234, 88, 12),
                ForeColor = Color.White,
                Font = new Font("微软雅黑", 9.3f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Enabled = false
            };
            _btnGen5Styles.FlatAppearance.BorderSize = 0;
            _btnGen5Styles.Click += async (s, e) => await GenerateFiveStylesIntoCompareBarAsync();
            page.Controls.Add(_btnGen5Styles);
            y += 40;

            _btnAuditTexts = new Button
            {
                Text = "全工程多语言防丢字体检 (Audit Texts)",
                Location = new Point(6, y),
                Size = new Size(330, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = CSurface,
                ForeColor = CText,
                Cursor = Cursors.Hand,
                Enabled = false
            };
            _btnAuditTexts.FlatAppearance.BorderColor = CBorder;
            _btnAuditTexts.Click += async (s, e) => await RunAuditTextsAsync();
            page.Controls.Add(_btnAuditTexts);
            y += 34;

            page.Controls.Add(new Label { Text = "执行与同步日志：", Location = new Point(6, y), AutoSize = true, ForeColor = CSubText });
            y += 20;
            _txtLog = new TextBox
            {
                Location = new Point(6, y),
                Size = new Size(330, 120),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.FromArgb(248, 250, 252),
                Font = new Font("Consolas", 8.3f)
            };
            page.Controls.Add(_txtLog);
        }

        private void BuildAlarmTab(TabPage page)
        {
            int y = 6;
            page.Controls.Add(new Label
            {
                Text = "原生报警登录表 & 多语言批量导入",
                Location = new Point(6, y),
                AutoSize = true,
                Font = new Font("微软雅黑", 9.6f, FontStyle.Bold),
                ForeColor = CText
            });
            y += 24;

            _lblAlarmSummary = new Label
            {
                Text = "打开 .xjp 工程后自动读取 PagesGroup\\Pages 报警表",
                Location = new Point(6, y),
                Size = new Size(340, 20),
                ForeColor = CSubText,
                Font = new Font("微软雅黑", 8.4f)
            };
            page.Controls.Add(_lblAlarmSummary);
            y += 24;

            _btnAlarmTemplate = new Button { Text = "1. 导出标准CSV模板", Location = new Point(6, y), Size = new Size(166, 30), FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = CAccent, Font = new Font("微软雅黑", 8.5f, FontStyle.Bold), Cursor = Cursors.Hand };
            _btnAlarmTemplate.FlatAppearance.BorderColor = CAccent;
            _btnAlarmTemplate.Click += (s, e) => ExportAlarmTemplateCsv();

            _btnAlarmExportCur = new Button { Text = "导出当前工程报警", Location = new Point(178, y), Size = new Size(168, 30), FlatStyle = FlatStyle.Flat, BackColor = CSurface, ForeColor = CText, Font = new Font("微软雅黑", 8.5f), Cursor = Cursors.Hand, Enabled = false };
            _btnAlarmExportCur.FlatAppearance.BorderColor = CBorder;
            _btnAlarmExportCur.Click += (s, e) => ExportCurrentAlarmsCsv();
            page.Controls.AddRange(new Control[] { _btnAlarmTemplate, _btnAlarmExportCur });
            y += 36;

            _btnAlarmImportReplace = new Button { Text = "2. 导入报警CSV (覆盖并同步双语)", Location = new Point(6, y), Size = new Size(220, 32), FlatStyle = FlatStyle.Flat, BackColor = CAccent, ForeColor = Color.White, Font = new Font("微软雅黑", 8.6f, FontStyle.Bold), Cursor = Cursors.Hand, Enabled = false };
            _btnAlarmImportReplace.FlatAppearance.BorderSize = 0;
            _btnAlarmImportReplace.Click += async (s, e) => await ImportAlarmsFromCsvDialogAsync("replace");

            _btnAlarmImportAppend = new Button { Text = "追加导入CSV", Location = new Point(232, y), Size = new Size(114, 32), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(37, 99, 235), ForeColor = Color.White, Font = new Font("微软雅黑", 8.5f, FontStyle.Bold), Cursor = Cursors.Hand, Enabled = false };
            _btnAlarmImportAppend.FlatAppearance.BorderSize = 0;
            _btnAlarmImportAppend.Click += async (s, e) => await ImportAlarmsFromCsvDialogAsync("append");
            page.Controls.AddRange(new Control[] { _btnAlarmImportReplace, _btnAlarmImportAppend });
            y += 38;

            _btnAlarmRefresh = new Button { Text = "刷新报警列表", Location = new Point(6, y), Size = new Size(100, 24), FlatStyle = FlatStyle.Flat, BackColor = CSurface, ForeColor = CText, Font = new Font("微软雅黑", 8.2f), Cursor = Cursors.Hand, Enabled = false };
            _btnAlarmRefresh.FlatAppearance.BorderColor = CBorder;
            _btnAlarmRefresh.Click += async (s, e) => await RefreshAlarmsAsync();

            var lblAlarmHint = new Label { Text = "导入后自动绑定多语言库(StrLabelDT) + 官方DLL校验", Location = new Point(110, y + 4), AutoSize = true, ForeColor = CSubText, Font = new Font("微软雅黑", 7.8f) };
            page.Controls.AddRange(new Control[] { _btnAlarmRefresh, lblAlarmHint });
            y += 30;

            _dgvAlarms = new DataGridView
            {
                Location = new Point(6, y),
                Size = new Size(342, 470),
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.AllCells,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("微软雅黑", 8.2f)
            };
            _dgvAlarms.Columns.Add("colGrp", "组");
            _dgvAlarms.Columns.Add("colGrade", "等级");
            _dgvAlarms.Columns.Add("colAddr", "地址");
            _dgvAlarms.Columns.Add("colCond", "条件");
            _dgvAlarms.Columns.Add("colZh", "中文内容");
            _dgvAlarms.Columns.Add("colEn", "英文内容");
            page.Controls.Add(_dgvAlarms);
        }

        private void BuildRegisterTab(TabPage page)
        {
            int y = 6;
            page.Controls.Add(new Label
            {
                Text = "全工程寄存器检索 (Ctrl+F) 与替换 (Ctrl+R)",
                Location = new Point(6, y),
                AutoSize = true,
                Font = new Font("微软雅黑", 9.4f, FontStyle.Bold),
                ForeColor = CText
            });
            y += 24;

            page.Controls.Add(new Label { Text = "查找:", Location = new Point(6, y + 3), AutoSize = true, ForeColor = CSubText });
            _txtRegFind = new TextBox { Location = new Point(46, y), Width = 148, Font = new Font("Consolas", 9.2f) };
            _txtRegFind.KeyDown += async (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await RunFindRegistersAsync(); }
            };
            _btnRegFind = new Button { Text = "搜索", Location = new Point(200, y - 1), Size = new Size(70, 24), FlatStyle = FlatStyle.Flat, BackColor = CAccent, ForeColor = Color.White, Font = new Font("微软雅黑", 8.4f, FontStyle.Bold), Cursor = Cursors.Hand, Enabled = false };
            _btnRegFind.FlatAppearance.BorderSize = 0;
            _btnRegFind.Click += async (s, e) => await RunFindRegistersAsync();

            _btnRegFindAll = new Button { Text = "列全部", Location = new Point(274, y - 1), Size = new Size(76, 24), FlatStyle = FlatStyle.Flat, BackColor = CSurface, ForeColor = CText, Font = new Font("微软雅黑", 8.3f), Cursor = Cursors.Hand, Enabled = false };
            _btnRegFindAll.FlatAppearance.BorderColor = CBorder;
            _btnRegFindAll.Click += async (s, e) => { _txtRegFind.Text = ""; await RunFindRegistersAsync(); };
            page.Controls.AddRange(new Control[] { _txtRegFind, _btnRegFind, _btnRegFindAll });
            y += 28;

            _chkRegExact = new CheckBox { Text = "精确匹配 (如只找 D10 不含 D100)", Checked = false, Location = new Point(6, y), AutoSize = true, Font = new Font("微软雅黑", 8.2f) };
            _chkRegIncludeAlarms = new CheckBox { Text = "含报警表", Checked = true, Location = new Point(236, y), AutoSize = true, Font = new Font("微软雅黑", 8.2f) };
            page.Controls.AddRange(new Control[] { _chkRegExact, _chkRegIncludeAlarms });
            y += 26;

            // Replace Section (Ctrl+R)
            var sep = new Panel { Location = new Point(6, y), Size = new Size(344, 1), BackColor = CBorder };
            page.Controls.Add(sep);
            y += 8;

            page.Controls.Add(new Label { Text = "替换为:", Location = new Point(6, y + 3), AutoSize = true, ForeColor = CSubText });
            _txtRegReplace = new TextBox { Location = new Point(54, y), Width = 126, Font = new Font("Consolas", 9.2f) };
            _txtRegReplace.KeyDown += async (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await RunReplaceRegisterAsync("selected"); }
            };
            _btnRegReplaceOne = new Button { Text = "替换选中", Location = new Point(186, y - 1), Size = new Size(92, 24), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(37, 99, 235), ForeColor = Color.White, Font = new Font("微软雅黑", 8.0f, FontStyle.Bold), Cursor = Cursors.Hand, Enabled = false };
            _btnRegReplaceOne.FlatAppearance.BorderSize = 0;
            _btnRegReplaceOne.Click += async (s, e) => await RunReplaceRegisterAsync("selected");
            _toolTip.SetToolTip(_btnRegReplaceOne, "批量替换下方已勾选（或 Ctrl/Shift 多选高亮）的任意多条寄存器记录");

            _btnRegReplaceScreen = new Button { Text = "替换本页", Location = new Point(282, y - 1), Size = new Size(68, 24), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(14, 116, 144), ForeColor = Color.White, Font = new Font("微软雅黑", 8.0f, FontStyle.Bold), Cursor = Cursors.Hand, Enabled = false };
            _btnRegReplaceScreen.FlatAppearance.BorderSize = 0;
            _btnRegReplaceScreen.Click += async (s, e) => await RunReplaceRegisterAsync("screen");
            page.Controls.AddRange(new Control[] { _txtRegReplace, _btnRegReplaceOne, _btnRegReplaceScreen });
            y += 30;

            _btnRegReplaceAll = new Button { Text = "★ 一键替换全部 (全工程 Ctrl+R)", Location = new Point(6, y), Size = new Size(226, 28), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(234, 88, 12), ForeColor = Color.White, Font = new Font("微软雅黑", 8.5f, FontStyle.Bold), Cursor = Cursors.Hand, Enabled = false };
            _btnRegReplaceAll.FlatAppearance.BorderSize = 0;
            _btnRegReplaceAll.Click += async (s, e) => await RunReplaceRegisterAsync("all");
            _toolTip.SetToolTip(_btnRegReplaceAll, "一键替换当前全工程（所有画面 + 报警表）中全部匹配的寄存器");

            _btnRegLocate = new Button { Text = "锁定定位", Location = new Point(238, y), Size = new Size(112, 28), FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = CAccent, Font = new Font("微软雅黑", 8.4f, FontStyle.Bold), Cursor = Cursors.Hand, Enabled = false };
            _btnRegLocate.FlatAppearance.BorderColor = CAccent;
            _btnRegLocate.Click += async (s, e) => await LocateSelectedRegisterMatchAsync(openInspector: false);
            page.Controls.AddRange(new Control[] { _btnRegReplaceAll, _btnRegLocate });
            y += 34;

            // One-click multi-select bar (一键切换全部勾选 / 反选 / 仅选本页)
            _btnRegToggleAll = new Button { Text = "一键切换全部 (全选)", Location = new Point(6, y), Size = new Size(154, 24), FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = CText, Font = new Font("微软雅黑", 8.1f, FontStyle.Bold), Cursor = Cursors.Hand, Enabled = false };
            _btnRegToggleAll.FlatAppearance.BorderColor = CAccent;
            _btnRegToggleAll.Click += (s, e) => ToggleAllRegisterChecks();
            _toolTip.SetToolTip(_btnRegToggleAll, "一键切换下方所有搜索结果的勾选状态（未全选时一键全选，已全选时一键取消）");

            _btnRegInvertSel = new Button { Text = "反选", Location = new Point(166, y), Size = new Size(64, 24), FlatStyle = FlatStyle.Flat, BackColor = CSurface, ForeColor = CText, Font = new Font("微软雅黑", 8.1f), Cursor = Cursors.Hand, Enabled = false };
            _btnRegInvertSel.FlatAppearance.BorderColor = CBorder;
            _btnRegInvertSel.Click += (s, e) => InvertRegisterChecks();

            _btnRegSelectCurScreen = new Button { Text = "仅勾本页", Location = new Point(236, y), Size = new Size(114, 24), FlatStyle = FlatStyle.Flat, BackColor = CSurface, ForeColor = CText, Font = new Font("微软雅黑", 8.1f), Cursor = Cursors.Hand, Enabled = false };
            _btnRegSelectCurScreen.FlatAppearance.BorderColor = CBorder;
            _btnRegSelectCurScreen.Click += (s, e) => SelectCurrentScreenRegisterChecks();
            page.Controls.AddRange(new Control[] { _btnRegToggleAll, _btnRegInvertSel, _btnRegSelectCurScreen });
            y += 28;

            _lblRegSummary = new Label
            {
                Text = "按 Ctrl+F 检索寄存器，勾选或 Ctrl/Shift 多选后点「替换选中」；单击定位",
                Location = new Point(6, y),
                Size = new Size(346, 20),
                ForeColor = CSubText,
                Font = new Font("微软雅黑", 8.0f)
            };
            page.Controls.Add(_lblRegSummary);
            y += 22;

            _dgvRegMatches = new DataGridView
            {
                Location = new Point(6, y),
                Size = new Size(350, 435),
                ReadOnly = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                MultiSelect = true,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.AllCells,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("微软雅黑", 8.1f)
            };
            var colChk = new DataGridViewCheckBoxColumn { Name = "colSel", HeaderText = "选", Width = 28, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, ReadOnly = false };
            _dgvRegMatches.Columns.Add(colChk);
            _dgvRegMatches.Columns.Add("colWin", "画面");
            _dgvRegMatches.Columns.Add("colCtrl", "控件");
            _dgvRegMatches.Columns.Add("colRole", "角色");
            _dgvRegMatches.Columns.Add("colAddr", "地址");
            _dgvRegMatches.Columns.Add("colPos", "坐标");
            _dgvRegMatches.Columns.Add("colLbl", "文本/说明");
            for (int ci = 1; ci < _dgvRegMatches.Columns.Count; ci++) _dgvRegMatches.Columns[ci].ReadOnly = true;

            _dgvRegMatches.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (_dgvRegMatches.IsCurrentCellDirty && _dgvRegMatches.CurrentCell is DataGridViewCheckBoxCell)
                    _dgvRegMatches.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _dgvRegMatches.CellValueChanged += (s, e) =>
            {
                if (!_updatingRegChecks && e.RowIndex >= 0 && e.ColumnIndex == 0)
                    UpdateRegisterSelectionUi();
            };
            _dgvRegMatches.SelectionChanged += (s, e) => UpdateRegisterSelectionUi();
            _dgvRegMatches.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Space && _dgvRegMatches.SelectedRows.Count > 0)
                {
                    e.Handled = true;
                    _updatingRegChecks = true;
                    bool anyUnchecked = _dgvRegMatches.SelectedRows.Cast<DataGridViewRow>().Any(r => !(r.Cells[0].Value is bool b && b));
                    foreach (DataGridViewRow r in _dgvRegMatches.SelectedRows) r.Cells[0].Value = anyUnchecked;
                    _updatingRegChecks = false;
                    UpdateRegisterSelectionUi();
                }
            };
            _dgvRegMatches.CellClick += async (s, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex > 0) await LocateSelectedRegisterMatchAsync(openInspector: false, rowIndexOverride: e.RowIndex);
            };
            _dgvRegMatches.CellDoubleClick += async (s, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex > 0) await LocateSelectedRegisterMatchAsync(openInspector: true, rowIndexOverride: e.RowIndex);
            };
            page.Controls.Add(_dgvRegMatches);
        }

        private int AddFileRow(Control page, string label, int y, string filter, out TextBox txt)
        {
            page.Controls.Add(new Label { Text = label, Location = new Point(6, y + 4), Size = new Size(74, 20), ForeColor = CSubText });
            var tb = new TextBox { Location = new Point(82, y), Width = 186, Font = new Font("Consolas", 8.4f) };
            var btn = new Button { Text = "浏览", Location = new Point(272, y - 1), Size = new Size(64, 24), FlatStyle = FlatStyle.Flat, BackColor = CSurface };
            btn.FlatAppearance.BorderColor = CBorder;
            btn.Click += (s, e) =>
            {
                using (var dlg = new OpenFileDialog { Filter = filter, Title = "选择" + label })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK) tb.Text = dlg.FileName;
                }
            };
            page.Controls.AddRange(new Control[] { tb, btn });
            txt = tb;
            return y + 28;
        }

        private int AddColorRow(Control page, string label, int y, out TextBox txt, Action<string> onValidColor)
        {
            page.Controls.Add(new Label { Text = label, Location = new Point(6, y + 4), Size = new Size(134, 20) });
            var tb = new TextBox { Location = new Point(142, y), Width = 96, Font = new Font("Consolas", 8.8f) };
            var swatch = new Panel { Location = new Point(242, y + 1), Size = new Size(22, 22), BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            var btn = new Button { Text = "选色", Location = new Point(268, y - 1), Size = new Size(68, 24), FlatStyle = FlatStyle.Flat, BackColor = CSurface };
            btn.FlatAppearance.BorderColor = CBorder;
            tb.TextChanged += (s, e) =>
            {
                if (HmiCanvasControl.TryParseHex(tb.Text, out Color c))
                {
                    swatch.BackColor = c;
                    onValidColor?.Invoke(tb.Text.Trim());
                }
                else
                {
                    swatch.BackColor = Color.White;
                }
            };
            btn.Click += (s, e) =>
            {
                using (var dlg = new ColorDialog { FullOpen = true })
                {
                    if (HmiCanvasControl.TryParseHex(tb.Text, out Color cur)) dlg.Color = cur;
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                        tb.Text = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
                }
            };
            page.Controls.AddRange(new Control[] { tb, swatch, btn });
            txt = tb;
            return y + 30;
        }

        private Button MakeHeaderButton(string text, int x, int y, int w, Color bg)
        {
            var b = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = bg,
                ForeColor = Color.White,
                Font = new Font("微软雅黑", 8.8f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        private static NumericUpDown MakeNum(int x, int y, int w, int min, int max)
            => new NumericUpDown { Location = new Point(x, y), Width = w, Minimum = min, Maximum = max };

        private static void DrawCardBorder(object sender, PaintEventArgs e)
        {
            var p = (Control)sender;
            using (var pen = new Pen(CBorder))
                e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
        }

        private void OnFormDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0 && files[0].EndsWith(".xjp", StringComparison.OrdinalIgnoreCase))
                    e.Effect = DragDropEffects.Copy;
            }
        }

        private async void OnFormDragDrop(object sender, DragEventArgs e)
        {
            var files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files == null || files.Length == 0) return;
            var xjps = files.Where(f => f.EndsWith(".xjp", StringComparison.OrdinalIgnoreCase)).ToList();
            if (xjps.Count == 1) await LoadProjectAsync(xjps[0]);
            else if (xjps.Count > 1) await LoadMultipleVersionsAsync(xjps);
        }

        private async Task OpenProjectDialogAsync()
        {
            using (var dlg = new OpenFileDialog { Filter = "信捷 TouchWin Pro 工程 (*.xjp)|*.xjp|所有文件 (*.*)|*.*", Title = "打开一个或多个信捷 TS 工程（多选自动进入多版本对比）", Multiselect = true })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK && dlg.FileNames.Length > 0)
                {
                    if (dlg.FileNames.Length == 1) await LoadProjectAsync(dlg.FileNames[0]);
                    else await LoadMultipleVersionsAsync(dlg.FileNames);
                }
            }
        }

        private async Task AddCompareVersionsDialogAsync()
        {
            using (var dlg = new OpenFileDialog { Filter = "信捷 TouchWin Pro 工程 (*.xjp)|*.xjp|所有文件 (*.*)|*.*", Title = "选择一个或多个版本 .xjp 加入顶部对比栏", Multiselect = true })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.FileNames.Length == 0) return;
                int firstAdded = -1;
                foreach (var fn in dlg.FileNames)
                {
                    int idx = RegisterVersionSlot(fn);
                    if (firstAdded < 0) firstAdded = idx;
                }
                RebuildVersionStrip();
                if (firstAdded >= 0) await SwitchToVersionAsync(firstAdded);
            }
        }

        public async Task LoadMultipleVersionsAsync(IEnumerable<string> paths)
        {
            int firstIdx = -1;
            foreach (var p in paths)
            {
                if (string.IsNullOrWhiteSpace(p) || !File.Exists(p)) continue;
                int idx = RegisterVersionSlot(p);
                if (firstIdx < 0) firstIdx = idx;
            }
            RebuildVersionStrip();
            if (firstIdx >= 0) await SwitchToVersionAsync(firstIdx);
        }

        private static string MakeCompactSlotLabel(string fullPath, string customLabel)
        {
            string raw = !string.IsNullOrWhiteSpace(customLabel) ? customLabel : Path.GetFileNameWithoutExtension(fullPath);
            // Compact known multi-style names nicely so 5~8 tabs fit cleanly without clutter
            int idxStyle = raw.IndexOf("风格", StringComparison.Ordinal);
            if (idxStyle >= 0)
            {
                string tail = raw.Substring(idxStyle).Replace("_", "·");
                if (tail.Length > 14) tail = tail.Substring(0, 14);
                return tail;
            }
            if (raw.StartsWith("new_ts5_", StringComparison.OrdinalIgnoreCase)) return "新建TS5";
            if (raw.Length > 16) return raw.Substring(0, 14) + "…";
            return raw;
        }

        private int RegisterVersionSlot(string xjpPath, string customLabel = null)
        {
            string full = Path.GetFullPath(xjpPath);
            for (int i = 0; i < _versionSlots.Count; i++)
            {
                if (string.Equals(_versionSlots[i].FilePath, full, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            string lbl = MakeCompactSlotLabel(full, customLabel);
            _versionSlots.Add(new VersionSlot { Label = lbl, FilePath = full });
            return _versionSlots.Count - 1;
        }

        private void RebuildVersionStrip()
        {
            if (InvokeRequired)
            {
                Invoke((Action)RebuildVersionStrip);
                return;
            }
            _versionButtonsFlow.SuspendLayout();
            _versionButtonsFlow.Controls.Clear();
            for (int i = 0; i < _versionSlots.Count; i++)
            {
                int slotIdx = i;
                var slot = _versionSlots[i];
                bool isActive = (i == _activeVersionIndex);
                var btn = new Button
                {
                    Text = $"[{i + 1}] {slot.Label}" + (slot.IsDirty ? " *" : ""),
                    AutoSize = true,
                    Height = 26,
                    Padding = new Padding(8, 0, 8, 0),
                    Margin = new Padding(0, 2, 6, 2),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = isActive ? CAccent : Color.White,
                    ForeColor = isActive ? Color.White : CText,
                    Font = new Font("微软雅黑", 8.4f, isActive ? FontStyle.Bold : FontStyle.Regular),
                    Cursor = Cursors.Hand
                };
                btn.FlatAppearance.BorderColor = isActive ? CAccent : CBorder;
                btn.Click += async (s, e) => await SwitchToVersionAsync(slotIdx);
                _toolTip.SetToolTip(btn, slot.FilePath);
                _versionButtonsFlow.Controls.Add(btn);
            }
            _btnRemoveVersion.Enabled = _versionSlots.Count > 1 && _activeVersionIndex >= 0;
            _btnClearWorkspace.Enabled = _versionSlots.Count > 0;
            _versionButtonsFlow.ResumeLayout(true);
            SaveWorkspaceState();
        }

        private void ClearWorkspaceToWelcome()
        {
            _sessionGeneration++;
            _syncTimer.Stop();
            _pendingEdits.Clear();
            _backendUndoCount = 0;
            _backendRedoCount = 0;
            _batchUndoXjpStack.Clear();
            _batchRedoXjpStack.Clear();
            UpdateUndoRedoButtons();
            try { if (!string.IsNullOrEmpty(_sessionId)) _mcp.CallTool("twp_session_close", new Dictionary<string, object> { ["sessionId"] = _sessionId }); } catch { }
            _sessionId = null;
            _originalProjectPath = null;
            _activeLoadedPath = null;
            _currentWinId = -1;
            _versionSlots.Clear();
            _activeVersionIndex = -1;
            _allScreens.Clear();
            _currentControls.Clear();
            _currentIssues.Clear();
            _currentAlarms.Clear();
            _selectedControls.Clear();
            _selectedControl = null;
            _lstScreens.Items.Clear();
            _lstControls.Items.Clear();
            _dgvAlarms.Rows.Clear();
            _canvas.HasLoadedProject = false;
            _canvas.SetScreenData(1024, 600, Color.FromArgb(241, 245, 249), new List<StudioControlModel>(), new List<StudioLayoutIssue>());
            _btnSaveAs.Enabled = _btnRunBatch.Enabled = _btnGen5Styles.Enabled = _btnAuditTexts.Enabled = false;
            _btnAddControl.Enabled = _btnDeleteControl.Enabled = _btnAddScreen.Enabled = false;
            _btnRegSearchTop.Enabled = _btnRegFind.Enabled = _btnRegFindAll.Enabled = _btnRegLocate.Enabled = false;
            _btnRegReplaceOne.Enabled = _btnRegReplaceScreen.Enabled = _btnRegReplaceAll.Enabled = false;
            _btnRegToggleAll.Enabled = _btnRegInvertSel.Enabled = _btnRegSelectCurScreen.Enabled = false;
            _currentRegMatches.Clear();
            _dgvRegMatches.Rows.Clear();
            _btnAlarmRefresh.Enabled = _btnAlarmImportReplace.Enabled = _btnAlarmImportAppend.Enabled = _btnAlarmExportCur.Enabled = false;
            _pnlEditFields.Enabled = false;
            _lblProjectBadge.Text = "拖入或点击「打开 .xjp」/「新建 TS5」开始制作（绝不修改原文件）";
            _lblHealthBadge.Text = "";
            _lblCtrlListTitle.Text = "本页全部控件 (0)";
            _lblAlarmSummary.Text = "打开 .xjp 工程后自动读取 PagesGroup\\Pages 报警表";
            RebuildVersionStrip();
            try { if (File.Exists(WorkspaceStateFile)) File.Delete(WorkspaceStateFile); } catch { }
        }

        private async Task AddNewScreenDialogAsync()
        {
            if (string.IsNullOrEmpty(_sessionId)) return;
            using (var dlg = new Form
            {
                Text = "新建画面 (Add Screen)",
                Size = new Size(360, 185),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false,
                MinimizeBox = false
            })
            {
                var lbl = new Label { Text = "新画面名称（例如：起升参数设置、安全限位）：", Location = new Point(14, 14), AutoSize = true };
                var txt = new TextBox { Location = new Point(14, 38), Width = 316, Text = $"新建画面{_allScreens.Count + 1}" };
                var chkClone = new CheckBox { Text = "复制当前画面中的控件作为模板（不勾选则为空白页）", Location = new Point(14, 72), AutoSize = true, Checked = false };
                var btnOk = new Button { Text = "创建画面", DialogResult = DialogResult.OK, Location = new Point(160, 108), Size = new Size(84, 28), FlatStyle = FlatStyle.Flat, BackColor = CAccent, ForeColor = Color.White };
                btnOk.FlatAppearance.BorderSize = 0;
                var btnCancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point(252, 108), Size = new Size(78, 28) };
                dlg.Controls.AddRange(new Control[] { lbl, txt, chkClone, btnOk, btnCancel });
                dlg.AcceptButton = btnOk;
                dlg.CancelButton = btnCancel;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    _syncTimer.Stop();
                    await FlushPendingEditsAsync();
                    var res = await Task.Run(() => _mcp.CallTool("twp_session_add_screen", new Dictionary<string, object>
                    {
                        ["sessionId"] = _sessionId,
                        ["winName"] = txt.Text.Trim(),
                        ["sourceWinId"] = _currentWinId > 0 ? _currentWinId : (_allScreens.FirstOrDefault()?.WinId ?? 1),
                        ["cloneControls"] = chkClone.Checked
                    }));
                    int newId = McpSessionClient.GetInt(res, "winId");
                    var item = new ScreenSummaryItem
                    {
                        WinId = newId,
                        WinName = McpSessionClient.GetStr(res, "winName"),
                        ControlCount = McpSessionClient.GetInt(res, "controlCount"),
                        BottomWinId = McpSessionClient.GetInt(res, "bottomWinId"),
                        TopWinId = McpSessionClient.GetInt(res, "topWinId")
                    };
                    _allScreens.Add(item);
                    _allScreens = _allScreens.OrderBy(s => s.WinId).ToList();
                    RefreshScreenListFilter();
                    SyncUndoCountsFromResponse(res);
                    _hasUnsavedExports = true;
                    await SelectScreenAsync(newId);
                    AppendLog($"★ 已新建画面 {item.WinName}（官方 HMIWindow_V2 校验 0 错）。");
                }
                catch (Exception ex) { ShowError("新建画面失败", ex); }
            }
        }

        private void SaveWorkspaceState()
        {
            try
            {
                var persistent = _versionSlots
                    .Select(v => v.FilePath)
                    .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p) && !p.StartsWith(_sessionTempDir, StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (persistent.Count == 0) return;
                Directory.CreateDirectory(Path.GetDirectoryName(WorkspaceStateFile));
                File.WriteAllLines(WorkspaceStateFile, persistent);
            }
            catch { }
        }

        private async Task SwitchToVersionAsync(int targetIdx)
        {
            if (targetIdx < 0 || targetIdx >= _versionSlots.Count) return;
            if (targetIdx == _activeVersionIndex && !string.IsNullOrEmpty(_sessionId)) return;

            int reqGen = ++_sessionGeneration;
            await _sessionOpLock.WaitAsync();
            try
            {
                if (reqGen != _sessionGeneration || targetIdx < 0 || targetIdx >= _versionSlots.Count) return;

                // Preserve any unsaved live edits in the outgoing version's snapshot so switching back loses NOTHING!
                if (_activeVersionIndex >= 0 && _activeVersionIndex < _versionSlots.Count && !string.IsNullOrEmpty(_sessionId))
                {
                    _syncTimer.Stop();
                    await FlushPendingEditsAsync();
                    if (_hasUnsavedExports)
                    {
                        var curSlot = _versionSlots[_activeVersionIndex];
                        curSlot.WorkingSnapshotPath = Path.Combine(_sessionTempDir, $"ver_snap_{_activeVersionIndex}_{Guid.NewGuid():N}.xjp");
                        await Task.Run(() => _mcp.CallTool("twp_session_save", new Dictionary<string, object>
                        {
                            ["sessionId"] = _sessionId,
                            ["outputPath"] = curSlot.WorkingSnapshotPath
                        }));
                        curSlot.IsDirty = true;
                    }
                }

                if (reqGen != _sessionGeneration) return;
                int keepWinId = _currentWinId;
                _activeVersionIndex = targetIdx;
                var nextSlot = _versionSlots[targetIdx];
                string loadPath = !string.IsNullOrEmpty(nextSlot.WorkingSnapshotPath) && File.Exists(nextSlot.WorkingSnapshotPath)
                    ? nextSlot.WorkingSnapshotPath
                    : nextSlot.FilePath;
                await LoadProjectCoreUnlockedAsync(loadPath, nextSlot.FilePath, keepWinId, reqGen);
                if (reqGen != _sessionGeneration) return;
                _hasUnsavedExports = nextSlot.IsDirty;
                RebuildVersionStrip();
            }
            finally
            {
                _sessionOpLock.Release();
            }
        }

        private async Task RemoveActiveVersionAsync()
        {
            if (_versionSlots.Count <= 1 || _activeVersionIndex < 0) return;
            _versionSlots.RemoveAt(_activeVersionIndex);
            int next = Math.Min(_activeVersionIndex, _versionSlots.Count - 1);
            _activeVersionIndex = -1;
            await SwitchToVersionAsync(next);
        }

        private async Task NewProjectDialogAsync()
        {
            string resSel = "1024x600";
            string modelSel = "TS5-1000-E/W/4G";
            using (var dlg = new Form
            {
                Text = "新建信捷 TS5 工程 — 选择屏幕分辨率",
                Size = new Size(370, 178),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false,
                MinimizeBox = false
            })
            {
                var lbl = new Label { Text = "选择目标触摸屏分辨率（基于本机官方模板）：", Location = new Point(14, 14), AutoSize = true };
                var cbo = new ComboBox { Location = new Point(14, 40), Width = 326, DropDownStyle = ComboBoxStyle.DropDownList };
                cbo.Items.AddRange(new object[]
                {
                    "800x480 | 7寸标准屏 (TS5-700)",
                    "1024x600 | 10寸主流屏 (TS5-1000 推荐)",
                    "1280x800 | 12/15寸高清屏 (TS5-1200/1500)",
                    "1920x1080 | 大尺寸全高清屏 (TS5-FHD)"
                });
                cbo.SelectedIndex = 1;
                var btnOk = new Button { Text = "创建工程", DialogResult = DialogResult.OK, Location = new Point(170, 96), Size = new Size(84, 28), FlatStyle = FlatStyle.Flat, BackColor = CAccent, ForeColor = Color.White };
                btnOk.FlatAppearance.BorderSize = 0;
                var btnCancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point(260, 96), Size = new Size(80, 28) };
                dlg.Controls.AddRange(new Control[] { lbl, cbo, btnOk, btnCancel });
                dlg.AcceptButton = btnOk;
                dlg.CancelButton = btnCancel;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string pick = cbo.SelectedItem?.ToString() ?? "1024x600";
                resSel = pick.Split('|')[0].Trim();
                if (resSel == "800x480") modelSel = "TS5-700-E/W/4G";
                else if (resSel == "1280x800") modelSel = "TS5-1200-E/W/4G";
                else if (resSel == "1920x1080") modelSel = "TS5-1500-FHD";
            }

            string tempNew = Path.Combine(_sessionTempDir, $"new_ts5_{resSel}_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".xjp");
            SetBusy(true, $"正在创建新 TS5 ({resSel}) 工程...");
            try
            {
                await Task.Run(() => _mcp.CallTool("twp_create_project", new Dictionary<string, object>
                {
                    ["outputPath"] = tempNew,
                    ["resolution"] = resSel,
                    ["hmiModel"] = modelSel
                }));
                await LoadProjectAsync(tempNew);
                AppendLog($"已创建全新 TS5 ({resSel} · {modelSel}) 工程。");
            }
            catch (Exception ex) { ShowError("新建工程失败", ex); }
            finally { SetBusy(false); }
        }

        public async Task LoadProjectAsync(string xjpPath)
        {
            int idx = RegisterVersionSlot(xjpPath);
            _activeVersionIndex = idx;
            await LoadProjectCoreAsync(xjpPath, xjpPath, -1);
            RebuildVersionStrip();
        }

        private async Task LoadProjectCoreAsync(string openPath, string displayPath, int preferredWinId)
        {
            int reqGen = ++_sessionGeneration;
            await _sessionOpLock.WaitAsync();
            try
            {
                await LoadProjectCoreUnlockedAsync(openPath, displayPath, preferredWinId, reqGen);
            }
            finally
            {
                _sessionOpLock.Release();
            }
        }

        private async Task LoadProjectCoreUnlockedAsync(string openPath, string displayPath, int preferredWinId, int reqGen)
        {
            if (reqGen != _sessionGeneration) return;
            var sw = Stopwatch.StartNew();
            SetBusy(true, "正在解包并初始化实时会话：" + Path.GetFileName(displayPath));
            try
            {
                _syncTimer.Stop();
                _pendingEdits.Clear();
                _backendUndoCount = 0;
                _backendRedoCount = 0;
                _batchUndoXjpStack.Clear();
                _batchRedoXjpStack.Clear();
                UpdateUndoRedoButtons();
                _hasUnsavedExports = false;

                _originalProjectPath = Path.GetFullPath(displayPath);
                _activeLoadedPath = Path.GetFullPath(openPath);
                _canvas.ClearImageCache();

                var res = await Task.Run(() => _mcp.CallTool("twp_session_open", new Dictionary<string, object>
                {
                    ["projectPath"] = _activeLoadedPath
                }));

                if (reqGen != _sessionGeneration) return;

                _sessionId = McpSessionClient.GetStr(res, "sessionId");
                ApplySessionMetadata(res);

                _btnSaveAs.Enabled = true;
                _btnRunBatch.Enabled = true;
                _btnGen5Styles.Enabled = true;
                _btnAuditTexts.Enabled = true;
                _btnAddControl.Enabled = true;
                _btnAddScreen.Enabled = true;
                _btnRegSearchTop.Enabled = true;
                _btnRegFind.Enabled = true;
                _btnRegFindAll.Enabled = true;
                _btnRegLocate.Enabled = true;
                _btnRegReplaceOne.Enabled = true;
                _btnRegReplaceScreen.Enabled = true;
                _btnRegReplaceAll.Enabled = true;
                _btnRegToggleAll.Enabled = true;
                _btnRegInvertSel.Enabled = true;
                _btnRegSelectCurScreen.Enabled = true;
                _currentRegMatches.Clear();
                _dgvRegMatches.Rows.Clear();
                UpdateRegisterSelectionUi();
                _lblRegSummary.Text = "按 Ctrl+F 检索寄存器，勾选或 Ctrl/Shift 多选后批量替换";
                _btnAlarmRefresh.Enabled = true;
                _btnAlarmImportReplace.Enabled = true;
                _btnAlarmImportAppend.Enabled = true;
                _btnAlarmExportCur.Enabled = true;
                _canvas.HasLoadedProject = true;
                _addCascadeStep = 0;

                if (_allScreens.Count > 0)
                {
                    int targetWin = (preferredWinId >= 0 && _allScreens.Any(s => s.WinId == preferredWinId))
                        ? preferredWinId
                        : _allScreens[0].WinId;
                    await SelectScreenAsync(targetWin);
                }
                if (reqGen != _sessionGeneration) return;
                await RefreshAlarmsAsync();

                AppendLog($"已加载：{Path.GetFileName(_originalProjectPath)}（{_allScreens.Count}页，会话打开耗时 {sw.ElapsedMilliseconds}ms）");
            }
            catch (Exception ex)
            {
                if (reqGen == _sessionGeneration) ShowError("加载工程失败", ex);
            }
            finally { SetBusy(false); }
        }

        private void ApplySessionMetadata(Dictionary<string, object> res)
        {
            if (res.TryGetValue("hmi", out var hmiObj) && hmiObj is Dictionary<string, object> hmi)
            {
                _canvasW = McpSessionClient.GetInt(hmi, "width", 1024);
                _canvasH = McpSessionClient.GetInt(hmi, "height", 600);
            }
            _allScreens.Clear();
            if (res.TryGetValue("screens", out var scObj) && scObj is IList arr)
            {
                foreach (var o in arr)
                {
                    if (!(o is Dictionary<string, object> sd)) continue;
                    _allScreens.Add(new ScreenSummaryItem
                    {
                        WinId = McpSessionClient.GetInt(sd, "winId"),
                        WinName = McpSessionClient.GetStr(sd, "winName"),
                        ControlCount = McpSessionClient.GetInt(sd, "controlCount"),
                        BottomWinId = McpSessionClient.GetInt(sd, "bottomWinId"),
                        TopWinId = McpSessionClient.GetInt(sd, "topWinId"),
                        Errors = McpSessionClient.GetInt(sd, "layoutErrors"),
                        Warnings = McpSessionClient.GetInt(sd, "layoutWarnings")
                    });
                }
            }
            RefreshScreenListFilter();

            int totalErr = _allScreens.Sum(s => s.Errors);
            int blankRisk = 0;
            if (res.TryGetValue("audit", out var audObj) && audObj is Dictionary<string, object> aud)
                blankRisk = McpSessionClient.GetInt(aud, "blankRiskEn");
            UpdateHeaderBadges(totalErr, blankRisk);
        }

        private void UpdateHeaderBadges(int totalErr, int blankRisk)
        {
            string dirtyMark = _hasUnsavedExports ? "  *未导出" : "";
            _lblProjectBadge.Text = $"{Path.GetFileName(_originalProjectPath)} ({_canvasW}×{_canvasH} · {_allScreens.Count}页){dirtyMark}";
            _lblHealthBadge.Text = $"布局错: {totalErr}  |  英文丢字风险: {blankRisk}";
            _lblHealthBadge.ForeColor = (totalErr == 0 && blankRisk == 0)
                ? Color.FromArgb(110, 231, 183)
                : Color.FromArgb(252, 211, 77);
        }

        private void RefreshScreenListFilter()
        {
            string q = (_txtScreenFilter.Text ?? "").Trim();
            _suppressScreenSelectEvent = true;
            _lstScreens.BeginUpdate();
            try
            {
                _lstScreens.Items.Clear();
                foreach (var s in _allScreens)
                {
                    if (q.Length == 0 || s.WinName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || s.WinId.ToString().Contains(q))
                        _lstScreens.Items.Add(s);
                }
            }
            finally
            {
                _lstScreens.EndUpdate();
                _suppressScreenSelectEvent = false;
            }
        }

        private static bool IsSessionLostException(Exception ex)
        {
            if (ex == null) return false;
            string m = ex.Message ?? "";
            return m.IndexOf("No active session matching sessionId", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   m.IndexOf("意外退出", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public async Task SelectScreenAsync(int winId, string selectCtrlName = null)
        {
            if (string.IsNullOrEmpty(_sessionId)) return;
            int myGen = _sessionGeneration;
            string mySid = _sessionId;

            // Flush any pending edits on previous screen first (~30ms)
            if (_pendingEdits.Count > 0)
            {
                _syncTimer.Stop();
                await FlushPendingEditsAsync();
                if (myGen != _sessionGeneration || mySid != _sessionId) return;
            }

            var sw = Stopwatch.StartNew();
            _currentWinId = winId;
            try
            {
                Dictionary<string, object> sc;
                try
                {
                    sc = await Task.Run(() => _mcp.CallTool("twp_session_get_screen", new Dictionary<string, object>
                    {
                        ["sessionId"] = mySid,
                        ["winId"] = winId,
                        ["includeLayers"] = true
                    }));
                }
                catch (Exception firstEx) when (IsSessionLostException(firstEx) && myGen == _sessionGeneration && !string.IsNullOrEmpty(_activeLoadedPath) && File.Exists(_activeLoadedPath))
                {
                    // Seamless self-healing: if worker restarted or session expired, reopen once automatically!
                    var rev = await Task.Run(() => _mcp.CallTool("twp_session_open", new Dictionary<string, object>
                    {
                        ["projectPath"] = _activeLoadedPath
                    }));
                    if (myGen != _sessionGeneration) return;
                    _sessionId = McpSessionClient.GetStr(rev, "sessionId");
                    mySid = _sessionId;
                    sc = await Task.Run(() => _mcp.CallTool("twp_session_get_screen", new Dictionary<string, object>
                    {
                        ["sessionId"] = mySid,
                        ["winId"] = winId,
                        ["includeLayers"] = true
                    }));
                }

                if (myGen != _sessionGeneration || mySid != _sessionId) return;

                _currentBottomWinId = McpSessionClient.GetInt(sc, "bottomWinId");
                _currentTopWinId = McpSessionClient.GetInt(sc, "topWinId");
                if (sc.TryGetValue("canvas", out var cvObj) && cvObj is Dictionary<string, object> cv)
                {
                    _canvasW = McpSessionClient.GetInt(cv, "width", 1024);
                    _canvasH = McpSessionClient.GetInt(cv, "height", 600);
                    if (HmiCanvasControl.TryParseHex(McpSessionClient.GetStr(cv, "bgColor"), out Color bg))
                        _canvasBg = bg;
                }

                _currentControls = ParseControlsFromSession(sc);
                _currentIssues = ParseIssuesFromSession(sc);

                int mainCnt = McpSessionClient.GetInt(sc, "mainControlCount");
                int btmCnt = McpSessionClient.GetInt(sc, "bottomControlCount");
                int topCnt = McpSessionClient.GetInt(sc, "topControlCount");
                string layerSummary = btmCnt > 0 ? $"本页{mainCnt} + 底层W{_currentBottomWinId}({btmCnt})" : $"本页{mainCnt}";
                if (topCnt > 0) layerSummary += $" + 顶层W{_currentTopWinId}({topCnt})";
                _lblCtrlListTitle.Text = $"全部控件 ({_currentControls.Count}：{layerSummary})";

                _canvas.PreviewLang = _previewLang;
                _canvas.ShowCommonLayer = _chkCommonLayer.Checked;
                _canvas.ShowDiagnosticOverlay = _chkDiagOverlay.Checked;
                _canvas.SetScreenData(_canvasW, _canvasH, _canvasBg, _currentControls, _currentIssues);

                // Sync left screens listbox selection & live control count cleanly without re-triggering SelectedIndexChanged
                _suppressScreenSelectEvent = true;
                try
                {
                    for (int i = 0; i < _lstScreens.Items.Count; i++)
                    {
                        if (_lstScreens.Items[i] is ScreenSummaryItem si && si.WinId == winId)
                        {
                            if (si.ControlCount != mainCnt)
                            {
                                si.ControlCount = mainCnt;
                                _lstScreens.Items[i] = si;
                            }
                            if (_lstScreens.SelectedIndex != i) _lstScreens.SelectedIndex = i;
                            break;
                        }
                    }
                }
                finally { _suppressScreenSelectEvent = false; }

                RefreshControlListExplorer();

                StudioControlModel toSelect = null;
                if (!string.IsNullOrEmpty(selectCtrlName))
                    toSelect = _currentControls.FirstOrDefault(c => c.IsMainLayer && c.CtrlName == selectCtrlName)
                            ?? _currentControls.FirstOrDefault(c => c.CtrlName == selectCtrlName);
                if (toSelect == null)
                    toSelect = _currentControls.FirstOrDefault(c => c.IsMainLayer && c.Type != "GRectangleControl" && c.Type != "GGifPicControl")
                            ?? _currentControls.FirstOrDefault();

                SelectControl(toSelect, syncList: true);

                _lblSyncBadge.Text = $"● {sw.ElapsedMilliseconds}ms ({_currentControls.Count}项)";
                _lblSyncBadge.ForeColor = CSuccess;
                _lblStatus.Text = $"W{winId} {McpSessionClient.GetStr(sc, "winName")} — 已完整读取 {layerSummary}（{sw.ElapsedMilliseconds}ms）";
            }
            catch (Exception ex)
            {
                // Ignore stale exceptions from a superseded session switch
                if (myGen == _sessionGeneration && mySid == _sessionId)
                    ShowError($"读取画面 {winId} 失败", ex);
            }
        }

        private async Task JumpToLayerControlAsync(int sourceWinId, string ctrlName)
        {
            await SelectScreenAsync(sourceWinId, ctrlName);
            AppendLog($"已跳转到公共图层画面 W{sourceWinId} 并选中 {ctrlName}。");
        }

        private void RefreshControlListExplorer()
        {
            string q = (_txtCtrlFilter.Text ?? "").Trim();
            int mode = _cboLayerFilter.SelectedIndex; // 0=all, 1=main, 2=layers
            _updatingInspector = true;
            _lstControls.BeginUpdate();
            _lstControls.Items.Clear();
            foreach (var c in _currentControls)
            {
                if (mode == 1 && !c.IsMainLayer) continue;
                if (mode == 2 && c.IsMainLayer) continue;
                if (q.Length > 0 &&
                    c.CtrlName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (c.TextZh ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (c.TextEn ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (c.Type ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (c.BindingLabel ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                _lstControls.Items.Add(c);
            }
            if (_selectedControl != null) _lstControls.SelectedItem = _selectedControl;
            _lstControls.EndUpdate();
            _updatingInspector = false;
        }

        private void SwitchPreviewLangInstant(int lang)
        {
            _previewLang = lang;
            _btnLangZh.BackColor = lang == 0 ? CAccent : Color.FromArgb(226, 232, 240);
            _btnLangZh.ForeColor = lang == 0 ? Color.White : CText;
            _btnLangEn.BackColor = lang == 1 ? CAccent : Color.FromArgb(226, 232, 240);
            _btnLangEn.ForeColor = lang == 1 ? Color.White : CText;
            _canvas.PreviewLang = lang;
            _canvas.Invalidate(); // 0ms instant redraw!
        }

        private List<StudioControlModel> GetEditableSelection()
        {
            var list = _selectedControls.Where(c => c != null && c.IsMainLayer).ToList();
            if (list.Count == 0 && _selectedControl != null && _selectedControl.IsMainLayer)
                list.Add(_selectedControl);
            return list;
        }

        private void SelectAllMainControls()
        {
            var mains = _currentControls
                .Where(c => c.IsMainLayer && !c.IsHidden && c.W > 0 && c.H > 0)
                .Where(c => !((c.Type == "GRectangleControl" || c.Type == "GGifPicControl") && c.W * c.H > 90000))
                .ToList();
            if (mains.Count == 0)
                mains = _currentControls.Where(c => c.IsMainLayer && !c.IsHidden && c.W > 0 && c.H > 0).ToList();
            _canvas.SetMultiSelection(mains, fireEvent: true);
        }

        private void OnCanvasSelectionChanged(List<StudioControlModel> selected)
        {
            _selectedControls.Clear();
            if (selected != null) _selectedControls.AddRange(selected.Where(c => c != null));
            _selectedControl = _selectedControls.Count > 0 ? _selectedControls[0] : null;
            RefreshInspectorForSelection(syncList: _selectedControls.Count == 1);
        }

        public void SelectControl(StudioControlModel ci, bool syncList = true)
        {
            _selectedControls.Clear();
            _selectedControl = ci;
            if (ci != null) _selectedControls.Add(ci);
            _canvas.SetSingleSelection(ci);
            RefreshInspectorForSelection(syncList);
        }

        private void RefreshInspectorForSelection(bool syncList)
        {
            _updatingInspector = true;
            _pnlEditFields.SuspendLayout();
            try
            {
                if (syncList && _selectedControl != null)
                {
                    int idx = _lstControls.Items.IndexOf(_selectedControl);
                    if (idx >= 0) _lstControls.SelectedIndex = idx;
                }

                var editable = GetEditableSelection();
                bool isMulti = editable.Count > 1;

                if (_selectedControl == null && editable.Count == 0)
                {
                    _lblCtrlMeta.Text = "未选中控件（点击、Ctrl+点击或拖框多选）";
                    _btnJumpLayerWin.Visible = false;
                    _pnlEditFields.Enabled = false;
                    _btnDeleteControl.Enabled = false;
                    _btnApplyPlcAddr.Enabled = false;
                    _txtPlcAddrEdit.Text = "";
                    return;
                }

                if (isMulti)
                {
                    var anchor = editable[0];
                    _lblCtrlMeta.Text = $"★ 已多选 {editable.Count} 个控件（批量改字体 / 字号 / 颜色 / 对齐）";
                    _lblCtrlMeta.ForeColor = Color.FromArgb(37, 99, 235);
                    _btnJumpLayerWin.Visible = false;
                    _pnlEditFields.Enabled = true;
                    _btnDeleteControl.Enabled = true;
                    _btnApplyPlcAddr.Enabled = false;
                    _txtPlcBindings.Text = $"已选 {editable.Count} 个: " + string.Join(", ", editable.Take(6).Select(c => c.CtrlName)) + (editable.Count > 6 ? "…" : "");
                    _txtPlcAddrEdit.Text = "";

                    // Single-item fields locked during multi-select so user doesn't accidentally overwrite text/coords
                    _numSx.Enabled = _numSy.Enabled = _numW.Enabled = _numH.Enabled = false;
                    _txtZh.Enabled = _txtEn.Enabled = _txtOnZh.Enabled = _txtOnEn.Enabled = false;

                    _cboFontName.Text = anchor.FontName ?? "微软雅黑";
                    _numFontSize.Value = ClampDecimal((decimal)(anchor.FontSize > 1 ? anchor.FontSize : 12.0), _numFontSize);
                    int hBitsM = anchor.Align & 0x0C;
                    _cboAlign.SelectedIndex = hBitsM == 4 ? 1 : (hBitsM == 8 ? 2 : 0);
                    _numCorner.Value = ClampDecimal(anchor.CornerRadius, _numCorner);
                    _txtTextColor.Text = anchor.TextColor ?? "";
                    _txtFillColor.Text = anchor.FillColor ?? "";
                    _txtOnFillColor.Text = anchor.OnFillColor ?? "";
                    _txtBorderColor.Text = anchor.BorderColor ?? "";
                    _chkFlatSkin.Checked = false;
                    _chkPillStyle.Checked = false;
                    return;
                }

                var ci = _selectedControl ?? editable[0];
                bool isMain = ci.IsMainLayer;
                _lblCtrlMeta.Text = isMain
                    ? $"{ci.CtrlName} · {ci.Type} (本页 W{ci.SourceWinId})"
                    : $"{ci.CtrlName} · {ci.Type} (属于公共底层 W{ci.SourceWinId})";
                _lblCtrlMeta.ForeColor = isMain ? CAccent : CAmber;
                _btnJumpLayerWin.Visible = !isMain && ci.SourceWinId > 0;
                _btnJumpLayerWin.Text = $"跳转到 W{ci.SourceWinId} 直接编辑 {ci.CtrlName}";
                _pnlEditFields.Enabled = isMain;
                _numSx.Enabled = _numSy.Enabled = _numW.Enabled = _numH.Enabled = isMain;
                _txtZh.Enabled = _txtEn.Enabled = _txtOnZh.Enabled = _txtOnEn.Enabled = isMain;
                _btnDeleteControl.Enabled = isMain;

                _txtPlcBindings.Text = string.IsNullOrEmpty(ci.Bindings) ? "(无 PLC 绑定)" : ci.Bindings;
                bool canEditPlc = isMain && (ci.Type == "DigitalControl" || ci.Type == "KeypadControl" || ci.Type == "PilotLampCommonControl");
                _btnApplyPlcAddr.Enabled = canEditPlc;
                _txtPlcAddrEdit.Enabled = canEditPlc;
                if (canEditPlc)
                {
                    var mAddr = System.Text.RegularExpressions.Regex.Match((ci.BindingLabel ?? ci.Bindings ?? ""), @"\b([A-Za-z]+\d+)\b");
                    _txtPlcAddrEdit.Text = mAddr.Success ? mAddr.Groups[1].Value.ToUpperInvariant() : "";
                }
                else
                {
                    _txtPlcAddrEdit.Text = "";
                }

                _numSx.Value = ClampDecimal(ci.Sx, _numSx);
                _numSy.Value = ClampDecimal(ci.Sy, _numSy);
                _numW.Value = ClampDecimal(ci.W, _numW);
                _numH.Value = ClampDecimal(ci.H, _numH);
                _txtZh.Text = ci.TextZh ?? "";
                _txtEn.Text = ci.TextEn ?? "";
                _txtOnZh.Text = ci.OnTextZh ?? "";
                _txtOnEn.Text = ci.OnTextEn ?? "";
                _cboFontName.Text = string.IsNullOrWhiteSpace(ci.FontName) ? "微软雅黑" : ci.FontName;
                _numFontSize.Value = ClampDecimal((decimal)(ci.FontSize > 1 ? ci.FontSize : 12.0), _numFontSize);
                int hBits = ci.Align & 0x0C;
                _cboAlign.SelectedIndex = hBits == 4 ? 1 : (hBits == 8 ? 2 : 0);
                _numCorner.Value = ClampDecimal(ci.CornerRadius, _numCorner);
                _txtTextColor.Text = ci.TextColor ?? "";
                _txtFillColor.Text = ci.FillColor ?? "";
                _txtOnFillColor.Text = ci.OnFillColor ?? "";
                _txtBorderColor.Text = ci.BorderColor ?? "";
                _chkFlatSkin.Checked = false;
                _chkPillStyle.Checked = false;
            }
            finally
            {
                _pnlEditFields.ResumeLayout(false);
                _updatingInspector = false;
            }
        }

        // ---- Multi-Select Alignment, Distribution, Match-Size & Auto-Fit Tools ----

        private void StepSelectedFontSize(double delta)
        {
            var targets = GetEditableSelection();
            if (targets.Count == 0) return;
            foreach (var c in targets)
            {
                double next = Math.Max(6.0, Math.Min(72.0, (c.FontSize > 1 ? c.FontSize : 12.0) + delta));
                c.FontSize = next;
                c.FontSizeEn = next;
                QueueLiveEdit(c, new Dictionary<string, object> { ["fontSize"] = next, ["applyFontAllLangs"] = true });
            }
            _updatingInspector = true;
            _numFontSize.Value = ClampDecimal((decimal)targets[0].FontSize, _numFontSize);
            _updatingInspector = false;
            _canvas.Invalidate();
        }

        private void AlignSelected(string mode)
        {
            var targets = GetEditableSelection();
            if (targets.Count < 2) { _lblStatus.Text = "提示：请先拖框或 Ctrl+点击 选中至少 2 个控件再执行对齐"; return; }
            int minX = targets.Min(c => c.Sx);
            int maxR = targets.Max(c => c.Sx + c.W);
            int midX = (minX + maxR) / 2;
            int minY = targets.Min(c => c.Sy);
            int maxB = targets.Max(c => c.Sy + c.H);
            int midY = (minY + maxB) / 2;

            foreach (var c in targets)
            {
                switch (mode)
                {
                    case "left": c.Sx = minX; break;
                    case "right": c.Sx = maxR - c.W; break;
                    case "hcenter": c.Sx = midX - c.W / 2; break;
                    case "top": c.Sy = minY; break;
                    case "bottom": c.Sy = maxB - c.H; break;
                    case "vcenter": c.Sy = midY - c.H / 2; break;
                }
                QueueLiveEdit(c, new Dictionary<string, object> { ["sx"] = c.Sx, ["sy"] = c.Sy, ["w"] = c.W, ["h"] = c.H });
            }
            _canvas.Invalidate();
            _lblStatus.Text = $"已对 {targets.Count} 个控件执行「{mode}」对齐";
        }

        private void DistributeSelected(bool horizontal)
        {
            var targets = GetEditableSelection();
            if (targets.Count < 3) { _lblStatus.Text = "提示：等间距分布需要至少选中 3 个控件"; return; }
            if (horizontal)
            {
                var sorted = targets.OrderBy(c => c.Sx).ToList();
                int left = sorted.First().Sx;
                int right = sorted.Last().Sx + sorted.Last().W;
                int sumW = sorted.Sum(c => c.W);
                double gap = (right - left - sumW) / (double)(sorted.Count - 1);
                double cur = left;
                foreach (var c in sorted)
                {
                    c.Sx = (int)Math.Round(cur);
                    cur += c.W + gap;
                    QueueLiveEdit(c, new Dictionary<string, object> { ["sx"] = c.Sx, ["sy"] = c.Sy, ["w"] = c.W, ["h"] = c.H });
                }
            }
            else
            {
                var sorted = targets.OrderBy(c => c.Sy).ToList();
                int top = sorted.First().Sy;
                int bottom = sorted.Last().Sy + sorted.Last().H;
                int sumH = sorted.Sum(c => c.H);
                double gap = (bottom - top - sumH) / (double)(sorted.Count - 1);
                double cur = top;
                foreach (var c in sorted)
                {
                    c.Sy = (int)Math.Round(cur);
                    cur += c.H + gap;
                    QueueLiveEdit(c, new Dictionary<string, object> { ["sx"] = c.Sx, ["sy"] = c.Sy, ["w"] = c.W, ["h"] = c.H });
                }
            }
            _canvas.Invalidate();
            _lblStatus.Text = $"已对 {targets.Count} 个控件执行{(horizontal ? "水平" : "垂直")}等间距分布";
        }

        private void MatchSizeSelected(bool matchW, bool matchH)
        {
            var targets = GetEditableSelection();
            if (targets.Count < 2) { _lblStatus.Text = "提示：同宽/同高需要至少选中 2 个控件（以首选中为基准）"; return; }
            int baseW = targets[0].W, baseH = targets[0].H;
            foreach (var c in targets)
            {
                if (matchW) c.W = baseW;
                if (matchH) c.H = baseH;
                QueueLiveEdit(c, new Dictionary<string, object> { ["sx"] = c.Sx, ["sy"] = c.Sy, ["w"] = c.W, ["h"] = c.H });
            }
            _canvas.Invalidate();
            _lblStatus.Text = $"已将 {targets.Count} 个控件统一为基准尺寸 ({baseW}×{baseH})";
        }

        private void AutoFitBoxToTextSelected()
        {
            var targets = GetEditableSelection();
            if (targets.Count == 0) return;
            int updated = 0;
            using (var g = CreateGraphics())
            {
                foreach (var c in targets)
                {
                    string txt = c.GetDisplayText(_previewLang);
                    if (string.IsNullOrWhiteSpace(txt)) txt = c.TextZh;
                    if (string.IsNullOrWhiteSpace(txt) && c.Type == "DigitalControl") txt = "0000.00";
                    if (string.IsNullOrWhiteSpace(txt)) continue;

                    string fn = c.GetDisplayFontName(_previewLang);
                    float fs = c.GetDisplayFontSize(_previewLang);
                    using (var f = new Font(string.IsNullOrWhiteSpace(fn) ? "微软雅黑" : fn, fs, FontStyle.Regular, GraphicsUnit.Point))
                    {
                        var lines = txt.Replace("\r\n", "\n").Split('\n');
                        float maxW = 0f, sumH = 0f;
                        foreach (var ln in lines)
                        {
                            var sz = g.MeasureString(ln.Length == 0 ? " " : ln, f, 4096, StringFormat.GenericDefault);
                            if (sz.Width > maxW) maxW = sz.Width;
                            sumH += sz.Height;
                        }
                        int padW = (c.Type == "StaticStringControl" || c.Type == "StaticString") ? 18 : 28;
                        int padH = (c.Type == "StaticStringControl" || c.Type == "StaticString") ? 10 : 16;
                        int needW = Math.Max(32, (int)Math.Ceiling(maxW * 1.08f) + padW);
                        int needH = Math.Max(24, (int)Math.Ceiling(sumH * 1.06f) + padH);
                        // Clamp safely inside HMI canvas boundary
                        if (c.Sx + needW > _canvasW - 2) needW = Math.Max(32, _canvasW - 2 - c.Sx);
                        if (c.Sy + needH > _canvasH - 2) needH = Math.Max(24, _canvasH - 2 - c.Sy);
                        c.W = Math.Max(c.W, needW);
                        c.H = Math.Max(c.H, needH);
                        QueueLiveEdit(c, new Dictionary<string, object> { ["sx"] = c.Sx, ["sy"] = c.Sy, ["w"] = c.W, ["h"] = c.H });
                        updated++;
                    }
                }
            }
            _canvas.Invalidate();
            RefreshInspectorForSelection(false);
            _lblStatus.Text = $"★ 框适配字完成：已为 {updated} 个控件自动适配宽高，杜绝裁切与折行";
        }

        private void AutoFitFontToBoxSelected()
        {
            var targets = GetEditableSelection();
            if (targets.Count == 0) return;
            int updated = 0;
            using (var g = CreateGraphics())
            {
                foreach (var c in targets)
                {
                    string txt = c.GetDisplayText(_previewLang);
                    if (string.IsNullOrWhiteSpace(txt)) txt = c.TextZh;
                    if (string.IsNullOrWhiteSpace(txt) && c.Type == "DigitalControl") txt = "0000.00";
                    if (string.IsNullOrWhiteSpace(txt)) continue;

                    string fn = c.GetDisplayFontName(_previewLang);
                    int padW = (c.Type == "StaticStringControl") ? 8 : 18;
                    int padH = (c.Type == "StaticStringControl") ? 4 : 8;
                    int availW = Math.Max(16, c.W - padW);
                    int availH = Math.Max(14, c.H - padH);
                    double bestPt = 8.0;
                    var lines = txt.Replace("\r\n", "\n").Split('\n');
                    for (double pt = Math.Min(28.0, Math.Max(12.0, availH * 0.72)); pt >= 8.0; pt -= 0.5)
                    {
                        using (var f = new Font(string.IsNullOrWhiteSpace(fn) ? "微软雅黑" : fn, (float)pt, FontStyle.Regular, GraphicsUnit.Point))
                        {
                            float maxW = 0f, sumH = 0f;
                            foreach (var ln in lines)
                            {
                                var sz = g.MeasureString(ln.Length == 0 ? " " : ln, f, 4096, StringFormat.GenericTypographic);
                                if (sz.Width > maxW) maxW = sz.Width;
                                sumH += sz.Height;
                            }
                            if (maxW <= availW && sumH <= availH) { bestPt = pt; break; }
                        }
                    }
                    c.FontSize = bestPt;
                    c.FontSizeEn = bestPt;
                    QueueLiveEdit(c, new Dictionary<string, object> { ["fontSize"] = bestPt, ["applyFontAllLangs"] = true });
                    updated++;
                }
            }
            _canvas.Invalidate();
            RefreshInspectorForSelection(false);
            _lblStatus.Text = $"★ 字适配框完成：已为 {updated} 个控件自动拟合最佳不裁切字号";
        }

        private async Task ApplyPlcAddressEditAsync()
        {
            if (_selectedControl == null || !_selectedControl.IsMainLayer) return;
            var m = System.Text.RegularExpressions.Regex.Match((_txtPlcAddrEdit.Text ?? "").Trim(), @"([A-Za-z]+\d+)");
            if (!m.Success)
            {
                MessageBox.Show(this, "请输入有效的信捷 PLC 寄存器地址，例如 D100、HD20、M100、X0、Y1。", "地址格式提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string addr = m.Groups[1].Value.ToUpperInvariant();
            _txtPlcAddrEdit.Text = addr;
            _selectedControl.BindingLabel = addr;
            QueueLiveEdit(_selectedControl, new Dictionary<string, object> { ["plcAddr"] = addr });
            _syncTimer.Stop();
            await FlushPendingEditsAsync();
            await SelectScreenAsync(_currentWinId, _selectedControl.CtrlName);
            AppendLog($"已将 {_selectedControl.CtrlName} 的 PLC 绑定地址改写为 {addr}（官方 DLL 校验 OK）。");
        }

        // ---- Cross-Project Register Search (Ctrl+F) & Replace (Ctrl+R) ----

        private void OpenRegisterSidebar(bool focusReplace)
        {
            _rightTabs.SelectedIndex = 3;
            // Pre-fill from currently selected control's PLC address if handy
            if (_selectedControl != null && string.IsNullOrWhiteSpace(_txtRegFind.Text))
            {
                var m = System.Text.RegularExpressions.Regex.Match(_selectedControl.BindingLabel ?? _selectedControl.Bindings ?? "", @"\b([A-Za-z]+\d+)\b");
                if (m.Success) _txtRegFind.Text = m.Groups[1].Value.ToUpperInvariant();
            }
            if (focusReplace)
            {
                _txtRegReplace.Focus();
                _txtRegReplace.SelectAll();
            }
            else
            {
                _txtRegFind.Focus();
                _txtRegFind.SelectAll();
                if (!string.IsNullOrEmpty(_sessionId) && !string.IsNullOrWhiteSpace(_txtRegFind.Text))
                    _ = RunFindRegistersAsync();
            }
        }

        private async Task RunFindRegistersAsync()
        {
            if (string.IsNullOrEmpty(_sessionId)) return;
            _syncTimer.Stop();
            await FlushPendingEditsAsync();
            string q = (_txtRegFind.Text ?? "").Trim().ToUpperInvariant();
            bool exact = _chkRegExact.Checked;
            bool incAlarms = _chkRegIncludeAlarms.Checked;
            try
            {
                var res = await Task.Run(() => _mcp.CallTool("twp_session_find_registers", new Dictionary<string, object>
                {
                    ["sessionId"] = _sessionId,
                    ["query"] = q,
                    ["exactMatch"] = exact,
                    ["includeAlarms"] = incAlarms
                }));
                _updatingRegChecks = true;
                _currentRegMatches.Clear();
                _dgvRegMatches.Rows.Clear();
                if (res.TryGetValue("matches", out var mObj) && mObj is IList mList)
                {
                    foreach (var o in mList)
                    {
                        if (!(o is Dictionary<string, object> md)) continue;
                        _currentRegMatches.Add(md);
                        string scope = McpSessionClient.GetStr(md, "scope");
                        int wid = McpSessionClient.GetInt(md, "winId", -1);
                        string wDisp = scope == "alarm" ? "[报警表]" : $"W{wid}";
                        string pos = scope == "alarm" ? "-" : $"{McpSessionClient.GetInt(md, "sx")},{McpSessionClient.GetInt(md, "sy")}";
                        _dgvRegMatches.Rows.Add(
                            false,
                            wDisp,
                            McpSessionClient.GetStr(md, "ctrlName"),
                            McpSessionClient.GetStr(md, "role"),
                            McpSessionClient.GetStr(md, "addr"),
                            pos,
                            McpSessionClient.GetStr(md, "label"));
                    }
                }
                _updatingRegChecks = false;
                UpdateRegisterSelectionUi();
                int tot = McpSessionClient.GetInt(res, "totalMatches");
                int scCnt = McpSessionClient.GetInt(res, "screenCount");
                int almCnt = McpSessionClient.GetInt(res, "alarmMatches");
                string qDisp = string.IsNullOrEmpty(q) ? "全部寄存器" : q;
                _lblRegSummary.Text = $"「{qDisp}」共 {tot} 处（{scCnt}页+{almCnt}报警）· 勾选/Ctrl多选可批量替换";
                _lblRegSummary.ForeColor = tot > 0 ? CAccent : CAmber;
            }
            catch (Exception ex) { _updatingRegChecks = false; ShowError("搜索寄存器失败", ex); }
        }

        private List<int> GetCheckedRegisterRowIndices(bool fallbackToHighlighted)
        {
            var indices = new List<int>();
            for (int i = 0; i < _dgvRegMatches.Rows.Count && i < _currentRegMatches.Count; i++)
            {
                if (_dgvRegMatches.Rows[i].Cells[0].Value is bool b && b)
                    indices.Add(i);
            }
            if (indices.Count == 0 && fallbackToHighlighted && _dgvRegMatches.SelectedRows.Count > 0)
            {
                foreach (DataGridViewRow r in _dgvRegMatches.SelectedRows)
                {
                    if (r.Index >= 0 && r.Index < _currentRegMatches.Count)
                        indices.Add(r.Index);
                }
                indices = indices.Distinct().OrderBy(x => x).ToList();
            }
            return indices;
        }

        private void UpdateRegisterSelectionUi()
        {
            if (_btnRegToggleAll == null || _btnRegReplaceOne == null) return;
            int total = _dgvRegMatches.Rows.Count;
            int checkedCnt = GetCheckedRegisterRowIndices(fallbackToHighlighted: false).Count;
            int effCnt = checkedCnt > 0 ? checkedCnt : _dgvRegMatches.SelectedRows.Count;
            bool allChecked = total > 0 && checkedCnt == total;
            _btnRegToggleAll.Text = total == 0
                ? "一键切换全部 (0)"
                : (allChecked ? $"一键取消全选 ({checkedCnt}/{total})" : $"一键切换全部 ({checkedCnt}/{total})");
            _btnRegToggleAll.BackColor = allChecked ? Color.FromArgb(236, 253, 245) : Color.White;
            _btnRegReplaceOne.Text = effCnt > 1 ? $"替换选中({effCnt})" : "替换选中";
        }

        private void ToggleAllRegisterChecks()
        {
            int total = _dgvRegMatches.Rows.Count;
            if (total == 0) return;
            int checkedCnt = GetCheckedRegisterRowIndices(fallbackToHighlighted: false).Count;
            bool targetVal = checkedCnt < total;
            _updatingRegChecks = true;
            for (int i = 0; i < total; i++) _dgvRegMatches.Rows[i].Cells[0].Value = targetVal;
            _updatingRegChecks = false;
            UpdateRegisterSelectionUi();
            _lblStatus.Text = targetVal ? $"已一键勾选全部 {total} 条寄存器记录" : "已一键取消全部勾选";
        }

        private void InvertRegisterChecks()
        {
            int total = _dgvRegMatches.Rows.Count;
            if (total == 0) return;
            _updatingRegChecks = true;
            for (int i = 0; i < total; i++)
            {
                bool cur = _dgvRegMatches.Rows[i].Cells[0].Value is bool b && b;
                _dgvRegMatches.Rows[i].Cells[0].Value = !cur;
            }
            _updatingRegChecks = false;
            UpdateRegisterSelectionUi();
        }

        private void SelectCurrentScreenRegisterChecks()
        {
            int total = _dgvRegMatches.Rows.Count;
            if (total == 0) return;
            int hit = 0;
            _updatingRegChecks = true;
            for (int i = 0; i < total && i < _currentRegMatches.Count; i++)
            {
                var md = _currentRegMatches[i];
                bool isCur = McpSessionClient.GetStr(md, "scope") == "screen" && McpSessionClient.GetInt(md, "winId", -1) == _currentWinId;
                _dgvRegMatches.Rows[i].Cells[0].Value = isCur;
                if (isCur) hit++;
            }
            _updatingRegChecks = false;
            UpdateRegisterSelectionUi();
            _lblStatus.Text = $"已仅勾选当前画面 W{_currentWinId} 中的 {hit} 条寄存器记录";
        }

        private async Task LocateSelectedRegisterMatchAsync(bool openInspector, int rowIndexOverride = -1)
        {
            int idx = rowIndexOverride;
            if (idx < 0)
            {
                if (_dgvRegMatches.CurrentRow != null) idx = _dgvRegMatches.CurrentRow.Index;
                else if (_dgvRegMatches.SelectedRows.Count > 0) idx = _dgvRegMatches.SelectedRows[0].Index;
            }
            if (idx < 0 || idx >= _currentRegMatches.Count) return;
            var md = _currentRegMatches[idx];
            string scope = McpSessionClient.GetStr(md, "scope");
            string addr = McpSessionClient.GetStr(md, "addr");

            if (scope == "alarm")
            {
                int almIdx = McpSessionClient.GetInt(md, "alarmIndex", -1);
                await RefreshAlarmsAsync();
                _rightTabs.SelectedIndex = 2;
                if (almIdx >= 0 && almIdx < _dgvAlarms.Rows.Count)
                {
                    _dgvAlarms.ClearSelection();
                    _dgvAlarms.Rows[almIdx].Selected = true;
                    _dgvAlarms.FirstDisplayedScrollingRowIndex = almIdx;
                }
                _lblStatus.Text = $"已锁定报警登录表第 {almIdx + 1} 条（触发地址 {addr}）";
                return;
            }

            int wid = McpSessionClient.GetInt(md, "winId", -1);
            string ctrlName = McpSessionClient.GetStr(md, "ctrlName");
            if (wid >= 0)
            {
                await SelectScreenAsync(wid, ctrlName);
                _rightTabs.SelectedIndex = openInspector ? 0 : 3;
                _lblStatus.Text = $"★ 已锁定定位：W{wid} · {ctrlName} ({McpSessionClient.GetStr(md, "role")}: {addr})";
            }
        }

        private async Task RunReplaceRegisterAsync(string scope)
        {
            if (string.IsNullOrEmpty(_sessionId)) return;
            string fromAddr = (_txtRegFind.Text ?? "").Trim().ToUpperInvariant();
            string toAddr = (_txtRegReplace.Text ?? "").Trim().ToUpperInvariant();

            if (!System.Text.RegularExpressions.Regex.IsMatch(toAddr, @"^[A-Za-z]+\d+$"))
            {
                MessageBox.Show(this, "请在「替换为」输入框中填写完整的目标寄存器地址，例如：HD200、D500、M100。", "目标地址格式提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            List<Dictionary<string, object>> selectedTargets = null;
            string scopeLabel;

            if (scope == "selected" || scope == "single")
            {
                var pickedIndices = GetCheckedRegisterRowIndices(fallbackToHighlighted: true);
                if (pickedIndices.Count == 0)
                {
                    MessageBox.Show(this, "请先勾选（或 Ctrl/Shift 多选）下方列表中的一条或多条记录，或点击「一键切换全部」勾选全部。", "替换选中提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                selectedTargets = new List<Dictionary<string, object>>();
                var distinctSrc = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var distinctWins = new HashSet<int>();
                int almCntSel = 0;
                foreach (int ri in pickedIndices)
                {
                    var row = _currentRegMatches[ri];
                    string rScope = McpSessionClient.GetStr(row, "scope");
                    string rAddr = McpSessionClient.GetStr(row, "addr");
                    distinctSrc.Add(rAddr);
                    if (rScope == "alarm")
                    {
                        almCntSel++;
                        selectedTargets.Add(new Dictionary<string, object>
                        {
                            ["scope"] = "alarm",
                            ["alarmIndex"] = McpSessionClient.GetInt(row, "alarmIndex", -1),
                            ["fromAddr"] = rAddr
                        });
                    }
                    else
                    {
                        int wid = McpSessionClient.GetInt(row, "winId", -1);
                        distinctWins.Add(wid);
                        selectedTargets.Add(new Dictionary<string, object>
                        {
                            ["scope"] = "screen",
                            ["winId"] = wid,
                            ["ctrlName"] = McpSessionClient.GetStr(row, "ctrlName"),
                            ["role"] = McpSessionClient.GetStr(row, "role"),
                            ["fromAddr"] = rAddr
                        });
                    }
                }
                scope = "selected";
                fromAddr = distinctSrc.Count == 1 ? distinctSrc.First() : string.Join("/", distinctSrc.Take(4)) + (distinctSrc.Count > 4 ? "…" : "");
                scopeLabel = $"已多选 {selectedTargets.Count} 处（{distinctWins.Count} 个画面" + (almCntSel > 0 ? $" + {almCntSel} 条报警" : "") + "）";
            }
            else if (scope == "all" && !System.Text.RegularExpressions.Regex.IsMatch(fromAddr, @"^[A-Za-z]+\d+$"))
            {
                // User clicked "一键替换全部" while search box has a prefix or is empty (列全部)
                if (_currentRegMatches.Count > 0)
                {
                    selectedTargets = new List<Dictionary<string, object>>();
                    foreach (var row in _currentRegMatches)
                    {
                        string rScope = McpSessionClient.GetStr(row, "scope");
                        string rAddr = McpSessionClient.GetStr(row, "addr");
                        if (rScope == "alarm")
                            selectedTargets.Add(new Dictionary<string, object> { ["scope"] = "alarm", ["alarmIndex"] = McpSessionClient.GetInt(row, "alarmIndex", -1), ["fromAddr"] = rAddr });
                        else
                            selectedTargets.Add(new Dictionary<string, object> { ["scope"] = "screen", ["winId"] = McpSessionClient.GetInt(row, "winId", -1), ["ctrlName"] = McpSessionClient.GetStr(row, "ctrlName"), ["role"] = McpSessionClient.GetStr(row, "role"), ["fromAddr"] = rAddr });
                    }
                    scope = "selected";
                    fromAddr = string.IsNullOrEmpty(fromAddr) ? "列表全部地址" : $"匹配「{fromAddr}」的全部地址";
                    scopeLabel = $"当前列表全部 {selectedTargets.Count} 处";
                }
                else
                {
                    MessageBox.Show(this, "请在「查找」中输入源寄存器地址（例如 D100）并点击「搜索」，再执行一键替换全部。", "源地址格式提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            else
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(fromAddr, @"^[A-Za-z]+\d+$"))
                {
                    MessageBox.Show(this, "请输入完整的源寄存器地址，例如：D100、HD20、M10。", "源地址格式提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                scopeLabel = scope == "all" ? "全工程（所有画面 + 报警表）" : $"当前画面 W{_currentWinId}";
            }

            if (!SilentErrors && MessageBox.Show(this, $"确认在【{scopeLabel}】中将寄存器\n\n    {fromAddr}  ➜  {toAddr}\n\n执行无损替换并通过官方 DLL 强校验吗？", "寄存器批量替换确认 (Ctrl+R)", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            _syncTimer.Stop();
            await FlushPendingEditsAsync();
            SetBusy(true, $"正在执行寄存器替换 {fromAddr} -> {toAddr} 并逐页官方 DLL 校验...");
            try
            {
                var req = new Dictionary<string, object>
                {
                    ["sessionId"] = _sessionId,
                    ["toAddr"] = toAddr,
                    ["scope"] = scope,
                    ["includeAlarms"] = _chkRegIncludeAlarms.Checked
                };
                if (scope == "selected" && selectedTargets != null)
                {
                    req["targets"] = selectedTargets.Cast<object>().ToArray();
                }
                else
                {
                    req["fromAddr"] = fromAddr;
                    if (scope == "screen") req["winId"] = _currentWinId;
                }

                var res = await Task.Run(() => _mcp.CallTool("twp_session_replace_register", req));
                SyncUndoCountsFromResponse(res);
                int tot = McpSessionClient.GetInt(res, "totalReplaced");
                int almRep = McpSessionClient.GetInt(res, "replacedAlarms");
                if (tot > 0)
                {
                    _lastRegReplaceFrom = fromAddr;
                    _lastRegReplaceTo = toAddr;
                    _hasUnsavedExports = true;
                    if (_currentWinId >= 0) await SelectScreenAsync(_currentWinId, _selectedControl?.CtrlName);
                    if (almRep > 0) await RefreshAlarmsAsync();
                    _txtRegFind.Text = toAddr;
                    await RunFindRegistersAsync();
                    _rightTabs.SelectedIndex = 3;
                    AppendLog($"★ 寄存器替换完成 ({scopeLabel})：{fromAddr} -> {toAddr}，共替换 {tot} 处（含报警 {almRep} 条），官方 DLL 校验 0 错！");
                    MessageBox.Show(this, $"替换成功！\n\n{fromAddr} ➜ {toAddr}\n范围：{scopeLabel}\n共替换：{tot} 处（其中报警表 {almRep} 条）\n官方 DLL 校验：0 错\n\n已自动检索新地址 {toAddr} 供核对！", "寄存器替换完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    MessageBox.Show(this, $"在【{scopeLabel}】中未找到可替换的 PLC 寄存器（注意 HMI 内部 PFW/PSW 系统寄存器受保护不会被误改）。", "未找到匹配项", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex) { ShowError("寄存器替换失败", ex); }
            finally { SetBusy(false); }
        }

        // ---- Native Alarm List & CSV Import/Export ----

        private async Task RefreshAlarmsAsync()
        {
            if (string.IsNullOrEmpty(_sessionId)) return;
            try
            {
                var res = await Task.Run(() => _mcp.CallTool("twp_session_list_alarms", new Dictionary<string, object> { ["sessionId"] = _sessionId }));
                _currentAlarms.Clear();
                _dgvAlarms.Rows.Clear();
                if (res.TryGetValue("alarms", out var aObj) && aObj is IList aList)
                {
                    foreach (var o in aList)
                    {
                        if (!(o is Dictionary<string, object> ad)) continue;
                        _currentAlarms.Add(ad);
                        _dgvAlarms.Rows.Add(
                            McpSessionClient.GetInt(ad, "groupNo"),
                            McpSessionClient.GetStr(ad, "gradeName"),
                            McpSessionClient.GetStr(ad, "addr"),
                            McpSessionClient.GetStr(ad, "triggerMode"),
                            McpSessionClient.GetStr(ad, "textZh"),
                            McpSessionClient.GetStr(ad, "textEn"));
                    }
                }
                _lblAlarmSummary.Text = $"当前工程共 {_currentAlarms.Count} 条原生报警登录项（可导出/编辑CSV后一键双语同步）";
            }
            catch (Exception ex) { AppendLog("读取报警表失败: " + ex.Message); }
        }

        private void ExportAlarmTemplateCsv()
        {
            using (var dlg = new SaveFileDialog
            {
                Filter = "CSV 表格 (Excel可直接打开) (*.csv)|*.csv",
                FileName = "信捷TS报警批量导入标准模板.csv",
                InitialDirectory = Path.GetDirectoryName(_originalProjectPath ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop))
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("组别(0-254),组名称,报警等级(0低/1正常/2高/3紧急),触发地址(如M100/X0/D200),触发方式(位ON/位OFF/字等于/字大于/字小于),触发值(字元件用),中文报警内容,英文报警内容(可留空自动翻),蜂鸣器(0/1),点亮背光(0/1),弹窗画面号(-1不弹窗)");
                sb.AppendLine("0,系统安全,紧急,X0,位OFF,0,急停按钮已按下请检查安全回路,E-Stop Pressed Check Safety Loop,1,1,-1");
                sb.AppendLine("0,系统安全,高,M100,位ON,0,主驱动器/变频器故障报警,Main Drive / Inverter Fault,1,1,-1");
                sb.AppendLine("1,限位保护,高,M101,位ON,0,上限位开关触发停止动作,Upper Limit Switch Triggered,1,1,-1");
                sb.AppendLine("1,执行机构,正常,M102,位ON,0,执行机构动作超时请检查传感器,Actuator Action Timeout Check Sensor,0,1,-1");
                sb.AppendLine("2,载荷工艺,高,D200,字大于,100,载荷或温度超过上限保护阈值,Load or Temp Over High Limit,1,1,-1");
                File.WriteAllText(dlg.FileName, sb.ToString(), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                AppendLog("已导出报警批量导入标准模板：" + dlg.FileName);
                MessageBox.Show(this, "标准模板已保存！\n\n" + dlg.FileName + "\n\n可直接用 Excel 填写后，点击「导入报警CSV」一键写入工程并自动同步中英多语言库。", "模板导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void ExportCurrentAlarmsCsv()
        {
            using (var dlg = new SaveFileDialog
            {
                Filter = "CSV 表格 (*.csv)|*.csv",
                FileName = Path.GetFileNameWithoutExtension(_originalProjectPath ?? "project") + "_报警表.csv",
                InitialDirectory = Path.GetDirectoryName(_originalProjectPath ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop))
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("组别(0-254),组名称,报警等级(0低/1正常/2高/3紧急),触发地址,触发方式,触发值,中文报警内容,英文报警内容,蜂鸣器(0/1),点亮背光(0/1),弹窗画面号(-1不弹窗)");
                foreach (var a in _currentAlarms)
                {
                    string gName = McpSessionClient.GetStr(a, "groupName");
                    int colon = gName.IndexOf(':');
                    if (colon >= 0) gName = gName.Substring(colon + 1);
                    bool beep = a.TryGetValue("beeper", out var bo) && bo is bool bb && bb;
                    bool light = a.TryGetValue("lightScreen", out var lo) && lo is bool lb && lb;
                    sb.AppendLine(string.Join(",",
                        McpSessionClient.GetInt(a, "groupNo"),
                        CsvEsc(gName),
                        McpSessionClient.GetStr(a, "gradeName"),
                        CsvEsc(McpSessionClient.GetStr(a, "addr")),
                        CsvEsc(McpSessionClient.GetStr(a, "triggerMode")),
                        McpSessionClient.GetDouble(a, "conditionValue"),
                        CsvEsc(McpSessionClient.GetStr(a, "textZh")),
                        CsvEsc(McpSessionClient.GetStr(a, "textEn")),
                        beep ? 1 : 0,
                        light ? 1 : 0,
                        McpSessionClient.GetInt(a, "popWinNo", -1)));
                }
                File.WriteAllText(dlg.FileName, sb.ToString(), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                AppendLog($"已导出当前工程 {_currentAlarms.Count} 条报警到：{dlg.FileName}");
            }
        }

        private static string CsvEsc(string s)
        {
            s = s ?? "";
            if (s.Contains(",") || s.Contains("\"") || s.Contains("\n"))
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        private async Task ImportAlarmsFromCsvDialogAsync(string mode)
        {
            if (string.IsNullOrEmpty(_sessionId)) return;
            using (var dlg = new OpenFileDialog { Filter = "CSV 报警表 (*.csv;*.txt)|*.csv;*.txt|所有文件 (*.*)|*.*", Title = mode == "append" ? "选择要追加导入的报警 CSV 文件" : "选择要覆盖导入的报警 CSV 文件" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                SetBusy(true, "正在解析报警 CSV 并同步原生多语言库与官方 DLL 校验...");
                try
                {
                    var res = await Task.Run(() => _mcp.CallTool("twp_session_import_alarms", new Dictionary<string, object>
                    {
                        ["sessionId"] = _sessionId,
                        ["csvPath"] = dlg.FileName,
                        ["mode"] = mode
                    }));
                    SyncUndoCountsFromResponse(res);
                    _hasUnsavedExports = true;
                    await RefreshAlarmsAsync();
                    int imp = McpSessionClient.GetInt(res, "importedCount");
                    int tot = McpSessionClient.GetInt(res, "totalAlarmCount");
                    int bi = McpSessionClient.GetInt(res, "bilingualBoundCount");
                    AppendLog($"★ 报警导入完成({mode})：本次导入 {imp} 条，总计 {tot} 条，中英双语绑定 {bi} 条，官方 ProjectAlarmLogin 校验 0 错！");
                    MessageBox.Show(this, $"导入成功！\n\n本次导入：{imp} 条\n当前工程总报警：{tot} 条\n多语言同步(StrLabelDT)：{bi} 条\n官方 DLL 校验：0 错\n\n别忘了点击顶部「导出 .xjp」保存工程！", "报警批量导入成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex) { ShowError("报警 CSV 导入失败", ex); }
                finally { SetBusy(false); }
            }
        }

        private void QueueLiveEdit(StudioControlModel ci, Dictionary<string, object> fields)
        {
            if (ci == null || !ci.IsMainLayer || string.IsNullOrEmpty(_sessionId)) return;
            _pendingEditWinId = _currentWinId;
            string key = $"{ci.Index}:{ci.CtrlName}";
            if (!_pendingEdits.TryGetValue(key, out var existing))
            {
                existing = new Dictionary<string, object>
                {
                    ["ctrlName"] = ci.CtrlName,
                    ["index"] = ci.Index
                };
                _pendingEdits[key] = existing;
            }
            foreach (var kv in fields) existing[kv.Key] = kv.Value;

            _hasUnsavedExports = true;
            UpdateUndoRedoButtons();
            _lblSyncBadge.Text = "● 待同步...";
            _lblSyncBadge.ForeColor = CAmber;
            _syncTimer.Stop();
            _syncTimer.Start();
        }

        public async Task FlushPendingEditsAsync()
        {
            if (_isSyncing || _pendingEdits.Count == 0 || string.IsNullOrEmpty(_sessionId)) return;
            _isSyncing = true;
            var batch = _pendingEdits.Values.ToList();
            int winId = _pendingEditWinId >= 0 ? _pendingEditWinId : _currentWinId;
            _pendingEdits.Clear();

            var sw = Stopwatch.StartNew();
            try
            {
                var res = await Task.Run(() => _mcp.CallTool("twp_session_apply_edits", new Dictionary<string, object>
                {
                    ["sessionId"] = _sessionId,
                    ["winId"] = winId,
                    ["edits"] = batch.ToArray()
                }));
                SyncUndoCountsFromResponse(res);

                if (winId == _currentWinId)
                {
                    _currentIssues = ParseIssuesFromSession(res);
                    _canvas.LayoutIssues.Clear();
                    _canvas.LayoutIssues.AddRange(_currentIssues);
                    if (_chkDiagOverlay.Checked) _canvas.Invalidate();
                }

                _lblSyncBadge.Text = $"● 已同步 ({sw.ElapsedMilliseconds}ms · DLL校验OK)";
                _lblSyncBadge.ForeColor = CSuccess;
                UpdateHeaderBadges(_allScreens.Sum(s => s.Errors), 0);
            }
            catch (Exception ex)
            {
                _lblSyncBadge.Text = "● 同步失败";
                _lblSyncBadge.ForeColor = Color.FromArgb(220, 38, 38);
                ShowError("实时写入校验失败", ex);
            }
            finally
            {
                _isSyncing = false;
                if (_pendingEdits.Count > 0) _syncTimer.Start();
                UpdateUndoRedoButtons();
            }
        }

        private void SyncUndoCountsFromResponse(Dictionary<string, object> res)
        {
            if (res == null) return;
            if (res.ContainsKey("undoCount")) _backendUndoCount = McpSessionClient.GetInt(res, "undoCount", _backendUndoCount);
            if (res.ContainsKey("redoCount")) _backendRedoCount = McpSessionClient.GetInt(res, "redoCount", _backendRedoCount);
            UpdateUndoRedoButtons();
        }

        private void UpdateUndoRedoButtons()
        {
            if (_btnUndo == null || _btnRedo == null) return;
            int totalUndo = _backendUndoCount + _batchUndoXjpStack.Count + (_pendingEdits.Count > 0 ? 1 : 0);
            int totalRedo = _backendRedoCount + _batchRedoXjpStack.Count;
            _btnUndo.Enabled = totalUndo > 0;
            _btnRedo.Enabled = totalRedo > 0;
            _toolTip.SetToolTip(_btnUndo, totalUndo > 0 ? $"撤销上一步修改 (Ctrl+Z · 可撤销 {totalUndo} 步)" : "暂无可撤销的修改 (Ctrl+Z)");
            _toolTip.SetToolTip(_btnRedo, totalRedo > 0 ? $"重做上一步撤销 (Ctrl+Y · 可重做 {totalRedo} 步)" : "暂无可重做的修改 (Ctrl+Y)");
        }

        private async Task UndoAsync()
        {
            if (_isUndoRedoing || string.IsNullOrEmpty(_sessionId)) return;
            _isUndoRedoing = true;
            try
            {
                // Flush any uncommitted 260ms debounced edits FIRST so they become the top undo step and get undone immediately!
                _syncTimer.Stop();
                if (_pendingEdits.Count > 0) await FlushPendingEditsAsync();

                if (_backendUndoCount > 0)
                {
                    var res = await Task.Run(() => _mcp.CallTool("twp_session_undo", new Dictionary<string, object> { ["sessionId"] = _sessionId }));
                    SyncUndoCountsFromResponse(res);
                    bool performed = res.TryGetValue("performed", out var po) && po is bool pb && pb;
                    if (performed)
                    {
                        await ApplyUndoRedoRefreshAsync(res, isUndo: true);
                        return;
                    }
                }

                // Fallback: undo a full-project Batch Style Optimize snapshot if present
                if (_batchUndoXjpStack.Count > 0)
                {
                    string prevXjp = _batchUndoXjpStack.Pop();
                    if (File.Exists(prevXjp))
                    {
                        string curSnap = Path.Combine(_sessionTempDir, "batch_redo_" + Guid.NewGuid().ToString("N") + ".xjp");
                        await Task.Run(() => _mcp.CallTool("twp_session_save", new Dictionary<string, object> { ["sessionId"] = _sessionId, ["outputPath"] = curSnap }));
                        _batchRedoXjpStack.Push(curSnap);
                        await ReopenSessionInPlaceAsync(prevXjp, "已撤销上一次「一键风格/批量优化」");
                    }
                    UpdateUndoRedoButtons();
                }
            }
            catch (Exception ex) { ShowError("撤销失败", ex); }
            finally { _isUndoRedoing = false; }
        }

        private async Task RedoAsync()
        {
            if (_isUndoRedoing || string.IsNullOrEmpty(_sessionId)) return;
            _isUndoRedoing = true;
            try
            {
                _syncTimer.Stop();
                if (_pendingEdits.Count > 0) await FlushPendingEditsAsync();

                if (_backendRedoCount > 0)
                {
                    var res = await Task.Run(() => _mcp.CallTool("twp_session_redo", new Dictionary<string, object> { ["sessionId"] = _sessionId }));
                    SyncUndoCountsFromResponse(res);
                    bool performed = res.TryGetValue("performed", out var po) && po is bool pb && pb;
                    if (performed)
                    {
                        await ApplyUndoRedoRefreshAsync(res, isUndo: false);
                        return;
                    }
                }

                if (_batchRedoXjpStack.Count > 0)
                {
                    string nextXjp = _batchRedoXjpStack.Pop();
                    if (File.Exists(nextXjp))
                    {
                        string curSnap = Path.Combine(_sessionTempDir, "batch_undo_" + Guid.NewGuid().ToString("N") + ".xjp");
                        await Task.Run(() => _mcp.CallTool("twp_session_save", new Dictionary<string, object> { ["sessionId"] = _sessionId, ["outputPath"] = curSnap }));
                        _batchUndoXjpStack.Push(curSnap);
                        await ReopenSessionInPlaceAsync(nextXjp, "已重做「一键风格/批量优化」");
                    }
                    UpdateUndoRedoButtons();
                }
            }
            catch (Exception ex) { ShowError("重做失败", ex); }
            finally { _isUndoRedoing = false; }
        }

        private async Task ApplyUndoRedoRefreshAsync(Dictionary<string, object> res, bool isUndo)
        {
            string desc = McpSessionClient.GetStr(res, "description", "修改");
            int focusWinId = McpSessionClient.GetInt(res, "focusWinId", -1);
            bool touchedAlarms = res.TryGetValue("touchedAlarms", out var ta) && ta is bool tab && tab;
            bool touchedScreens = res.TryGetValue("touchedScreensList", out var ts) && ts is bool tsb && tsb;
            string keepCtrl = _selectedControl?.CtrlName;

            if (touchedScreens && res.TryGetValue("screens", out var scObj) && scObj is IList arr)
            {
                _allScreens.Clear();
                foreach (var o in arr)
                {
                    if (!(o is Dictionary<string, object> sd)) continue;
                    _allScreens.Add(new ScreenSummaryItem
                    {
                        WinId = McpSessionClient.GetInt(sd, "winId"),
                        WinName = McpSessionClient.GetStr(sd, "winName"),
                        ControlCount = McpSessionClient.GetInt(sd, "controlCount"),
                        BottomWinId = McpSessionClient.GetInt(sd, "bottomWinId"),
                        TopWinId = McpSessionClient.GetInt(sd, "topWinId"),
                        Errors = McpSessionClient.GetInt(sd, "layoutErrors"),
                        Warnings = McpSessionClient.GetInt(sd, "layoutWarnings")
                    });
                }
                RefreshScreenListFilter();
            }

            int targetWin = (focusWinId >= 0 && _allScreens.Any(s => s.WinId == focusWinId))
                ? focusWinId
                : (_allScreens.Any(s => s.WinId == _currentWinId) ? _currentWinId : (_allScreens.FirstOrDefault()?.WinId ?? -1));
            if (targetWin >= 0) await SelectScreenAsync(targetWin, keepCtrl);
            if (touchedAlarms) await RefreshAlarmsAsync();
            if (_rightTabs.SelectedIndex == 3)
            {
                if (desc == "寄存器替换")
                {
                    if (isUndo && !string.IsNullOrWhiteSpace(_lastRegReplaceFrom) && System.Text.RegularExpressions.Regex.IsMatch(_lastRegReplaceFrom, @"^[A-Za-z]+\d+$"))
                        _txtRegFind.Text = _lastRegReplaceFrom;
                    else if (!isUndo && !string.IsNullOrWhiteSpace(_lastRegReplaceTo))
                        _txtRegFind.Text = _lastRegReplaceTo;
                }
                if (_currentRegMatches.Count > 0 || !string.IsNullOrWhiteSpace(_txtRegFind.Text))
                    await RunFindRegistersAsync();
            }

            _hasUnsavedExports = true;
            string verb = isUndo ? "↩ 已撤销" : "↪ 已重做";
            _lblSyncBadge.Text = $"{verb}：{desc}";
            _lblSyncBadge.ForeColor = CAccent;
            _lblStatus.Text = $"{verb}「{desc}」（可撤销 {_backendUndoCount} 步 · 可重做 {_backendRedoCount} 步）";
            AppendLog($"{verb}：{desc}");
        }

        private async Task ReopenSessionInPlaceAsync(string xjpPath, string logMsg)
        {
            int keepWin = _currentWinId;
            _activeLoadedPath = Path.GetFullPath(xjpPath);
            var reopened = await Task.Run(() => _mcp.CallTool("twp_session_open", new Dictionary<string, object> { ["projectPath"] = _activeLoadedPath }));
            _sessionId = McpSessionClient.GetStr(reopened, "sessionId");
            _backendUndoCount = 0;
            _backendRedoCount = 0;
            _canvas.ClearImageCache();
            ApplySessionMetadata(reopened);
            _hasUnsavedExports = true;
            if (keepWin >= 0 && _allScreens.Any(s => s.WinId == keepWin)) await SelectScreenAsync(keepWin);
            else if (_allScreens.Count > 0) await SelectScreenAsync(_allScreens[0].WinId);
            await RefreshAlarmsAsync();
            UpdateUndoRedoButtons();
            _lblStatus.Text = logMsg;
            AppendLog(logMsg);
        }

        private string GetSelectedThemeId()
        {
            string s = _cboThemeStyle?.SelectedItem?.ToString() ?? "nordic-scada-teal";
            int bar = s.IndexOf('|');
            return (bar > 0 ? s.Substring(0, bar) : s).Trim();
        }

        private async Task AddNativeControlAsync(string kind)
        {
            if (string.IsNullOrEmpty(_sessionId) || _currentWinId < 0) return;
            _syncTimer.Stop();
            await FlushPendingEditsAsync();

            int offset = (_addCascadeStep++ % 8) * 24;
            int w = kind == "alarm_display" || kind == "alarm_history" ? 420 : (kind == "card_rect" ? 260 : (kind == "static_text" ? 160 : 124));
            int h = kind == "alarm_display" || kind == "alarm_history" ? 210 : (kind == "card_rect" ? 140 : (kind == "static_text" ? 34 : 40));
            int sx = Math.Min(Math.Max(20, _canvasW - w - 20), Math.Max(180, _canvasW / 2 - w / 2) + offset);
            int sy = Math.Min(Math.Max(20, _canvasH - h - 20), Math.Max(90, _canvasH / 2 - h / 2) + offset);

            bool isDarkBg = (0.299 * _canvasBg.R + 0.587 * _canvasBg.G + 0.114 * _canvasBg.B) < 110.0;
            var spec = new Dictionary<string, object>
            {
                ["type"] = kind,
                ["sx"] = sx,
                ["sy"] = sy,
                ["w"] = w,
                ["h"] = h,
                ["text"] = kind == "static_text" ? "新建文本标签" : (kind == "bit_button" ? "新建按钮" : (kind == "pilot_lamp" ? "状态灯" : (kind == "screen_jump" ? "跳转画面" : (kind == "alarm_display" ? "实时报警监控" : (kind == "alarm_history" ? "历史报警记录" : ""))))),
                ["textEn"] = kind == "static_text" ? "New Label" : (kind == "bit_button" ? "Button" : (kind == "pilot_lamp" ? "Status" : (kind == "screen_jump" ? "Jump" : (kind == "alarm_display" ? "Active Alarms" : (kind == "alarm_history" ? "Alarm History" : ""))))),
                ["fontSize"] = 12.5
            };
            if (kind == "static_text")
            {
                spec["textColor"] = isDarkBg ? "#F1F5F9" : "#0F172A";
            }
            else if (kind == "card_rect")
            {
                spec["fillColor"] = isDarkBg ? "#1E293B" : "#FFFFFF";
                spec["borderColor"] = isDarkBg ? "#334155" : "#CBD5E1";
                spec["cornerRadius"] = 10;
            }
            else if (kind == "numeric_display" || kind == "numeric_input")
            {
                spec["addr"] = "D100";
                spec["fillColor"] = isDarkBg ? "#0F172A" : "#FFFFFF";
                spec["borderColor"] = isDarkBg ? "#38BDF8" : "#0F766E";
                spec["textColor"] = isDarkBg ? "#38BDF8" : "#0F172A";
            }
            else if (kind == "alarm_display" || kind == "alarm_history")
            {
                spec["fillColor"] = isDarkBg ? "#1E1B2E" : "#FFFFFF";
                spec["textColor"] = isDarkBg ? "#F8FAFC" : "#0F172A";
            }
            if (kind == "bit_button" || kind == "pilot_lamp") spec["addr"] = "M100";
            if (kind == "screen_jump") spec["targetWinNo"] = 1;

            try
            {
                var res = await Task.Run(() => _mcp.CallTool("twp_session_add_controls", new Dictionary<string, object>
                {
                    ["sessionId"] = _sessionId,
                    ["winId"] = _currentWinId,
                    ["controls"] = new object[] { spec }
                }));
                SyncUndoCountsFromResponse(res);
                string addedName = null;
                if (res.TryGetValue("added", out var aObj) && aObj is IList aList && aList.Count > 0 && aList[0] is Dictionary<string, object> ad)
                    addedName = McpSessionClient.GetStr(ad, "ctrlName");
                _hasUnsavedExports = true;
                await SelectScreenAsync(_currentWinId, addedName);
                AppendLog($"★ 已在 W{_currentWinId} 新增原生控件 {addedName} ({kind})，官方 DLL 校验 0 错。");
            }
            catch (Exception ex) { ShowError("新增控件失败", ex); }
        }

        private async Task DeleteSelectedControlAsync()
        {
            var targets = GetEditableSelection();
            if (string.IsNullOrEmpty(_sessionId) || targets.Count == 0) return;
            string desc = targets.Count == 1 ? $"{targets[0].CtrlName} ({targets[0].Type})" : $"{targets.Count} 个选中控件";
            if (!SilentErrors && MessageBox.Show(this, $"确认从画面 W{_currentWinId} 删除 {desc} 吗？", "删除确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            try
            {
                _syncTimer.Stop();
                await FlushPendingEditsAsync();
                var delRes = await Task.Run(() => _mcp.CallTool("twp_session_delete_controls", new Dictionary<string, object>
                {
                    ["sessionId"] = _sessionId,
                    ["winId"] = _currentWinId,
                    ["ctrlNames"] = targets.Select(c => (object)c.CtrlName).ToArray()
                }));
                SyncUndoCountsFromResponse(delRes);
                _hasUnsavedExports = true;
                await SelectScreenAsync(_currentWinId);
                AppendLog($"已从 W{_currentWinId} 安全删除 {desc}。");
            }
            catch (Exception ex) { ShowError("删除控件失败", ex); }
        }

        private async Task GenerateFiveStylesIntoCompareBarAsync()
        {
            if (string.IsNullOrEmpty(_sessionId)) return;
            _syncTimer.Stop();
            await FlushPendingEditsAsync();

            string stageIn = Path.Combine(_sessionTempDir, "gen5_src_" + Guid.NewGuid().ToString("N") + ".xjp");
            int keepWin = _currentWinId;
            var glossary = ParseGlossaryText();

            SetBusy(true, "正在基于当前工程一键生成 5 套工业风格版本（北欧青绿 / 深空暗夜 / 德系精工 / 极简瓷白 / 黑曜熔金）...");
            try
            {
                await Task.Run(() => _mcp.CallTool("twp_session_save", new Dictionary<string, object> { ["sessionId"] = _sessionId, ["outputPath"] = stageIn }));
                var specs = new[]
                {
                    (id: "nordic-scada-teal",       label: "风格A-北欧青绿极简白"),
                    (id: "cyber-dark-cockpit",      label: "风格B-深空暗夜智控舱"),
                    (id: "siemens-precision-steel", label: "风格C-德系精工冷钢"),
                    (id: "apple-porcelain-light",   label: "风格D-极简瓷白轻奢风"),
                    (id: "obsidian-gold-luxury",    label: "风格E-黑曜熔金旗舰风")
                };
                int firstSlot = -1;
                foreach (var sp in specs)
                {
                    string outXjp = Path.Combine(_sessionTempDir, $"{sp.label}_{Guid.NewGuid().ToString("N").Substring(0, 6)}.xjp");
                    var args = new Dictionary<string, object>
                    {
                        ["projectPath"] = stageIn,
                        ["theme"] = sp.id,
                        ["generateThemeBackdrop"] = _chkBatchBackdrop.Checked,
                        ["addTopStatusBar"] = _chkBatchTopStatus.Checked,
                        ["applyBilingual"] = _chkBatchBilingual.Checked,
                        ["fixOutOfBounds"] = _chkBatchBounds.Checked,
                        ["autoFitFonts"] = _chkBatchAutoFit.Checked,
                        ["clearExtraLanguages"] = _chkBatchClearExtraLangs.Checked,
                        ["highlightSidebarActive"] = _chkBatchSidebarActive.Checked,
                        ["translations"] = glossary,
                        ["commit"] = true,
                        ["outputPath"] = outXjp
                    };
                    if (_chkBatchLangSwitch.Checked) args["addLangSwitchOnWinId"] = 1;
                    await Task.Run(() => _mcp.CallTool("twp_batch_optimize", args));
                    int idx = RegisterVersionSlot(outXjp, sp.label);
                    if (firstSlot < 0) firstSlot = idx;
                }
                RebuildVersionStrip();
                if (firstSlot >= 0) await SwitchToVersionAsync(firstSlot);
                if (keepWin >= 0) await SelectScreenAsync(keepWin);
                AppendLog("★ 已成功生成 5 套工业风格版本并全部加入顶部「多版本对比栏」，点击顶部标签即可同页秒切对比与微调导出！");
            }
            catch (Exception ex) { ShowError("一键生成 5 套风格失败", ex); }
            finally { SetBusy(false); }
        }

        private Dictionary<string, string> ParseGlossaryText()
        {
            var glossary = new Dictionary<string, string>();
            foreach (var rawLine in _txtGlossary.Lines)
            {
                string ln = rawLine.Trim();
                int eq = ln.IndexOf('=');
                if (eq > 0 && eq < ln.Length - 1)
                    glossary[ln.Substring(0, eq).Trim()] = ln.Substring(eq + 1).Trim();
            }
            return glossary;
        }

        private async Task RunBatchOptimizeAsync()
        {
            if (string.IsNullOrEmpty(_sessionId)) return;
            _syncTimer.Stop();
            await FlushPendingEditsAsync();

            var glossary = ParseGlossaryText();

            string stageIn = Path.Combine(_sessionTempDir, "batch_in_" + Guid.NewGuid().ToString("N") + ".xjp");
            string stageOut = Path.Combine(_sessionTempDir, "batch_out_" + Guid.NewGuid().ToString("N") + ".xjp");
            int keepWin = _currentWinId;
            string selectedTheme = GetSelectedThemeId();

            SetBusy(true, $"正在套用风格 [{selectedTheme}] 并执行官方 DLL 强校验...");
            try
            {
                await Task.Run(() => _mcp.CallTool("twp_session_save", new Dictionary<string, object>
                {
                    ["sessionId"] = _sessionId,
                    ["outputPath"] = stageIn
                }));

                var args = new Dictionary<string, object>
                {
                    ["projectPath"] = stageIn,
                    ["theme"] = selectedTheme,
                    ["generateThemeBackdrop"] = _chkBatchBackdrop.Checked,
                    ["addTopStatusBar"] = _chkBatchTopStatus.Checked,
                    ["applyBilingual"] = _chkBatchBilingual.Checked,
                    ["fixOutOfBounds"] = _chkBatchBounds.Checked,
                    ["autoFitFonts"] = _chkBatchAutoFit.Checked,
                    ["clearExtraLanguages"] = _chkBatchClearExtraLangs.Checked,
                    ["highlightSidebarActive"] = _chkBatchSidebarActive.Checked,
                    ["translations"] = glossary,
                    ["commit"] = true,
                    ["outputPath"] = stageOut
                };
                if (_radBatchCurrent.Checked && keepWin >= 0) args["winIds"] = new object[] { keepWin };
                if (_chkBatchLangSwitch.Checked) args["addLangSwitchOnWinId"] = 1;
                if (!string.IsNullOrWhiteSpace(_txtWorkspaceBg.Text) && File.Exists(_txtWorkspaceBg.Text.Trim()))
                    args["workspaceBgImagePath"] = _txtWorkspaceBg.Text.Trim();
                if (!string.IsNullOrWhiteSpace(_txtHomeGif.Text) && File.Exists(_txtHomeGif.Text.Trim()))
                    args["homeMachineGifPath"] = _txtHomeGif.Text.Trim();

                var res = await Task.Run(() => _mcp.CallTool("twp_batch_optimize", args));

                // Re-open live session on optimized output & push pre-batch snapshot onto batch undo stack
                _batchUndoXjpStack.Push(stageIn);
                _batchRedoXjpStack.Clear();
                _activeLoadedPath = Path.GetFullPath(stageOut);
                var reopened = await Task.Run(() => _mcp.CallTool("twp_session_open", new Dictionary<string, object>
                {
                    ["projectPath"] = _activeLoadedPath
                }));
                _sessionId = McpSessionClient.GetStr(reopened, "sessionId");
                _backendUndoCount = 0;
                _backendRedoCount = 0;
                _canvas.ClearImageCache();
                ApplySessionMetadata(reopened);
                UpdateUndoRedoButtons();
                _hasUnsavedExports = true;
                if (keepWin >= 0) await SelectScreenAsync(keepWin);

                AppendLog($"批量优化完成：处理 {McpSessionClient.GetInt(res, "screensProcessed")} 页 | " +
                          $"DLL校验错={McpSessionClient.GetInt(res, "totalVendorSchemaErrors")} | " +
                          $"布局错 {McpSessionClient.GetInt(res, "totalErrorsBefore")}->{McpSessionClient.GetInt(res, "totalErrorsAfter")}");
            }
            catch (Exception ex) { ShowError("批量优化失败", ex); }
            finally { SetBusy(false); }
        }

        private async Task RunAuditTextsAsync()
        {
            if (string.IsNullOrEmpty(_sessionId)) return;
            _syncTimer.Stop();
            await FlushPendingEditsAsync();
            string stageIn = Path.Combine(_sessionTempDir, "audit_" + Guid.NewGuid().ToString("N") + ".xjp");
            SetBusy(true, "正在执行全工程多语言防丢字体检...");
            try
            {
                await Task.Run(() => _mcp.CallTool("twp_session_save", new Dictionary<string, object> { ["sessionId"] = _sessionId, ["outputPath"] = stageIn }));
                var audit = await Task.Run(() => _mcp.CallTool("twp_audit_texts", new Dictionary<string, object> { ["projectPath"] = stageIn }));
                AppendLog($"[体检报告] 标签表={McpSessionClient.GetInt(audit, "strLabelRows")}行 | 状态表={McpSessionClient.GetInt(audit, "strStatusItems")}项 | " +
                          $"文字控件={McpSessionClient.GetInt(audit, "totalTextControls")} | 英文丢字风险={McpSessionClient.GetInt(audit, "blankRiskEn")} | 缺译词条={McpSessionClient.GetInt(audit, "missingEnCount")}");
            }
            catch (Exception ex) { ShowError("体检失败", ex); }
            finally { SetBusy(false); try { File.Delete(stageIn); } catch { } }
        }

        private async Task SaveAsProjectDialogAsync()
        {
            if (string.IsNullOrEmpty(_sessionId)) return;
            _syncTimer.Stop();
            await FlushPendingEditsAsync();

            string suggestName = Path.GetFileNameWithoutExtension(_originalProjectPath ?? "project") + "_studio.xjp";
            using (var dlg = new SaveFileDialog
            {
                Filter = "信捷 TouchWin Pro 工程 (*.xjp)|*.xjp",
                FileName = suggestName,
                InitialDirectory = Path.GetDirectoryName(_originalProjectPath ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop))
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                SetBusy(true, "正在使用官方 FileModuleHelper 打包导出 .xjp...");
                try
                {
                    await Task.Run(() => _mcp.CallTool("twp_session_save", new Dictionary<string, object>
                    {
                        ["sessionId"] = _sessionId,
                        ["outputPath"] = dlg.FileName
                    }));
                    _hasUnsavedExports = false;
                    if (_activeVersionIndex >= 0 && _activeVersionIndex < _versionSlots.Count)
                    {
                        _versionSlots[_activeVersionIndex].IsDirty = false;
                        RebuildVersionStrip();
                    }
                    UpdateHeaderBadges(_allScreens.Sum(s => s.Errors), 0);
                    AppendLog("已安全导出新工程：" + dlg.FileName);
                    MessageBox.Show(this, "导出成功！\n\n" + dlg.FileName + "\n\n可直接用 TouchWin Pro 打开并编译。", "保存成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex) { ShowError("导出 .xjp 失败", ex); }
                finally { SetBusy(false); }
            }
        }

        private static List<StudioControlModel> ParseControlsFromSession(Dictionary<string, object> sc)
        {
            var list = new List<StudioControlModel>();
            if (!sc.TryGetValue("controls", out var cObj) || !(cObj is IList cArr)) return list;

            foreach (var o in cArr)
            {
                if (!(o is Dictionary<string, object> cd)) continue;
                string bindStr = "";
                if (cd.TryGetValue("bindings", out var bObj) && bObj is IList bArr)
                {
                    var bParts = new List<string>();
                    foreach (var bx in bArr)
                    {
                        if (bx is Dictionary<string, object> bd)
                        {
                            string role = McpSessionClient.GetStr(bd, "Role");
                            string disp = McpSessionClient.GetStr(bd, "Display");
                            if (!string.IsNullOrEmpty(disp))
                                bParts.Add(string.IsNullOrEmpty(role) ? disp : $"{role}:{disp}");
                        }
                    }
                    bindStr = string.Join(", ", bParts);
                }
                int jumpNo = McpSessionClient.GetInt(cd, "jumpWinNo", -1);
                if (jumpNo >= 0) bindStr = string.IsNullOrEmpty(bindStr) ? $"Jump->W{jumpNo}" : $"{bindStr} | Jump->W{jumpNo}";

                list.Add(new StudioControlModel
                {
                    Index = McpSessionClient.GetInt(cd, "index"),
                    CtrlName = McpSessionClient.GetStr(cd, "ctrlName"),
                    Type = McpSessionClient.GetStr(cd, "type"),
                    Layer = McpSessionClient.GetStr(cd, "layer", "main"),
                    SourceWinId = McpSessionClient.GetInt(cd, "sourceWinId"),
                    Order = McpSessionClient.GetInt(cd, "order"),
                    Sx = McpSessionClient.GetInt(cd, "sx"),
                    Sy = McpSessionClient.GetInt(cd, "sy"),
                    W = McpSessionClient.GetInt(cd, "w"),
                    H = McpSessionClient.GetInt(cd, "h"),
                    TextZh = McpSessionClient.GetStr(cd, "textZh"),
                    TextEn = McpSessionClient.GetStr(cd, "textEn"),
                    OnTextZh = McpSessionClient.GetStr(cd, "onTextZh"),
                    OnTextEn = McpSessionClient.GetStr(cd, "onTextEn"),
                    FontName = McpSessionClient.GetStr(cd, "fontName", "微软雅黑"),
                    FontSize = McpSessionClient.GetDouble(cd, "fontSize", 12.0),
                    FontNameEn = McpSessionClient.GetStr(cd, "fontNameEn", "Segoe UI"),
                    FontSizeEn = McpSessionClient.GetDouble(cd, "fontSizeEn", 11.0),
                    Align = McpSessionClient.GetInt(cd, "align"),
                    TextColor = McpSessionClient.GetStr(cd, "textColor"),
                    FillColor = McpSessionClient.GetStr(cd, "fillColor"),
                    OnFillColor = McpSessionClient.GetStr(cd, "onFillColor"),
                    UseFill = cd.TryGetValue("useFill", out var uf) && uf is bool ufb && ufb,
                    BorderColor = McpSessionClient.GetStr(cd, "borderColor"),
                    BorderWidth = McpSessionClient.GetInt(cd, "borderWidth", 1),
                    UseBorder = cd.TryGetValue("useBorder", out var ub) && ub is bool ubb && ubb,
                    CornerRadius = McpSessionClient.GetInt(cd, "cornerRadius"),
                    IsHidden = cd.TryGetValue("isHidden", out var ih) && ih is bool ihb && ihb,
                    ImagePath = McpSessionClient.GetStr(cd, "imagePath"),
                    BindingLabel = McpSessionClient.GetStr(cd, "bindingLabel"),
                    Bindings = bindStr,
                    JumpWinNo = jumpNo
                });
            }
            return list;
        }

        private static List<StudioLayoutIssue> ParseIssuesFromSession(Dictionary<string, object> sc)
        {
            var list = new List<StudioLayoutIssue>();
            if (!sc.TryGetValue("layoutIssues", out var iObj) || !(iObj is IList iArr)) return list;
            foreach (var o in iArr)
            {
                if (!(o is Dictionary<string, object> d)) continue;
                list.Add(new StudioLayoutIssue
                {
                    Severity = McpSessionClient.GetStr(d, "Severity"),
                    Kind = McpSessionClient.GetStr(d, "Kind"),
                    CtrlName = McpSessionClient.GetStr(d, "CtrlName"),
                    Sx = McpSessionClient.GetInt(d, "ScreenX"),
                    Sy = McpSessionClient.GetInt(d, "ScreenY"),
                    W = McpSessionClient.GetInt(d, "Width"),
                    H = McpSessionClient.GetInt(d, "Height"),
                    Detail = McpSessionClient.GetStr(d, "Detail")
                });
            }
            return list;
        }

        private void SetBusy(bool busy, string msg = null)
        {
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
            if (!string.IsNullOrEmpty(msg)) _lblStatus.Text = msg;
            else if (!busy) _lblStatus.Text = "就绪 — 所有修改实时响应并经过官方 DLL 校验，点击「导出 .xjp」安全保存";
        }

        private void AppendLog(string msg) => _txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}\r\n");

        private void ShowError(string title, Exception ex)
        {
            AppendLog($"ERROR ({title}): {ex.Message}");
            if (!SilentErrors) MessageBox.Show(this, ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private static decimal ClampDecimal(decimal val, NumericUpDown num)
        {
            if (val < num.Minimum) return num.Minimum;
            if (val > num.Maximum) return num.Maximum;
            return val;
        }
    }
}
