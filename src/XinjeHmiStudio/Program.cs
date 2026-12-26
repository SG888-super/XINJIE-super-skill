using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace XinjeHmiStudio
{
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args.Length >= 2 && string.Equals(args[0], "--self-test", StringComparison.OrdinalIgnoreCase))
            {
                string xjpPath = args[1];
                string screenshotPath = args.Length >= 3 ? args[2] : null;
                return RunSelfTest(xjpPath, screenshotPath);
            }

            try
            {
                using (var mcp = new McpSessionClient())
                {
                    bool cleanStart = false;
                    var initFiles = new List<string>();
                    foreach (var a in args)
                    {
                        if (string.IsNullOrWhiteSpace(a)) continue;
                        if (string.Equals(a, "--clean", StringComparison.OrdinalIgnoreCase))
                        {
                            cleanStart = true;
                            continue;
                        }
                        if (File.Exists(a) && a.EndsWith(".xjp", StringComparison.OrdinalIgnoreCase))
                            initFiles.Add(Path.GetFullPath(a));
                        else if (Directory.Exists(a))
                        {
                            foreach (var f in Directory.GetFiles(a, "*.xjp"))
                                initFiles.Add(Path.GetFullPath(f));
                        }
                    }
                    Application.Run(new MainForm(mcp, initFiles, cleanStart));
                }
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "XinjeHmiStudio 启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static int RunSelfTest(string xjpPath, string screenshotPath)
        {
            try
            {
                using (var mcp = new McpSessionClient())
                {
                    // 1. Dynamically discover the project's screens & controls (works for ANY customer .xjp!)
                    var swOpen = System.Diagnostics.Stopwatch.StartNew();
                    var sess = mcp.CallTool("twp_session_open", new Dictionary<string, object> { ["projectPath"] = xjpPath });
                    long openMs = swOpen.ElapsedMilliseconds;
                    string sid = McpSessionClient.GetStr(sess, "sessionId");
                    int screens = McpSessionClient.GetInt(sess, "userScreenCount");

                    int targetWinId = 1;
                    if (sess.TryGetValue("screens", out var scObj) && scObj is System.Collections.IList scList && scList.Count > 0)
                    {
                        foreach (var item in scList)
                        {
                            if (item is Dictionary<string, object> sd)
                            {
                                targetWinId = McpSessionClient.GetInt(sd, "winId", 1);
                                if (McpSessionClient.GetInt(sd, "controlCount") > 0) break;
                            }
                        }
                    }

                    var swGet = System.Diagnostics.Stopwatch.StartNew();
                    var scData = mcp.CallTool("twp_session_get_screen", new Dictionary<string, object> { ["sessionId"] = sid, ["winId"] = targetWinId, ["includeLayers"] = true });
                    long getMs = swGet.ElapsedMilliseconds;
                    int mainCnt = McpSessionClient.GetInt(scData, "mainControlCount");
                    int btmCnt = McpSessionClient.GetInt(scData, "bottomControlCount");

                    string firstCtrlName = null;
                    if (scData.TryGetValue("controls", out var cObj) && cObj is System.Collections.IList cList)
                    {
                        foreach (var item in cList)
                        {
                            if (item is Dictionary<string, object> cd && McpSessionClient.GetStr(cd, "layer") == "main")
                            {
                                firstCtrlName = McpSessionClient.GetStr(cd, "ctrlName");
                                if (!string.IsNullOrEmpty(firstCtrlName)) break;
                            }
                        }
                    }

                    long editMs = 0;
                    int vErr = 0;
                    if (!string.IsNullOrEmpty(firstCtrlName))
                    {
                        var swEdit = System.Diagnostics.Stopwatch.StartNew();
                        var editRes = mcp.CallTool("twp_session_apply_edits", new Dictionary<string, object>
                        {
                            ["sessionId"] = sid,
                            ["winId"] = targetWinId,
                            ["edits"] = new object[] { new Dictionary<string, object> { ["ctrlName"] = firstCtrlName, ["fontSize"] = 12.0 } }
                        });
                        editMs = swEdit.ElapsedMilliseconds;
                        vErr = McpSessionClient.GetInt(editRes, "vendorSchemaErrors");
                    }
                    mcp.CallTool("twp_session_close", new Dictionary<string, object> { ["sessionId"] = sid });

                    // 2. Render actual MainForm UI with loaded project & capture screenshot(s) for visual verification
                    if (!string.IsNullOrWhiteSpace(screenshotPath))
                    {
                        using (var form = new MainForm(mcp, (IEnumerable<string>)null, skipAutoRestore: true))
                        {
                            form.SilentErrors = true;
                            form.StartPosition = FormStartPosition.Manual;
                            form.Location = new Point(-2000, -2000);
                            form.Show();
                            var loadTask = form.LoadProjectAsync(xjpPath);
                            while (!loadTask.IsCompleted) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                            loadTask.GetAwaiter().GetResult();

                            string dir = Path.GetDirectoryName(Path.GetFullPath(screenshotPath));
                            Directory.CreateDirectory(dir);
                            Application.DoEvents();

                            var selTask = form.SelectScreenAsync(targetWinId);
                            while (!selTask.IsCompleted) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                            selTask.GetAwaiter().GetResult();
                            Application.DoEvents();

                            using (var bmp = new Bitmap(form.Width, form.Height))
                            {
                                form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                                bmp.Save(screenshotPath, System.Drawing.Imaging.ImageFormat.Png);
                            }
                            form.Close();
                        }
                    }

                    string summary = $"SELF_TEST_OK screens={screens} targetWin={targetWinId} main={mainCnt} bottom={btmCnt} openMs={openMs} getScreenMs={getMs} liveEditMs={editMs} vendorErr={vErr}";
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "xinje_studio_selftest.txt"), summary);
                    return (screens > 0 && vErr == 0) ? 0 : 2;
                }
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "xinje_studio_selftest.txt"), "SELF_TEST_FAIL: " + ex);
                return 1;
            }
        }
    }
}
