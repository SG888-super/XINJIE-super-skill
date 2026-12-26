using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace XinjeTouchWinPro.McpServer
{
    public sealed class TouchWinProTemplateInfo
    {
        public string Resolution { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public string TemplatePath { get; set; }
        public string Variant { get; set; }
    }

    public static class TouchWinProLocator
    {
        public static string ResolveTouchWinProDir(string explicitDir = null)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(explicitDir))
                candidates.Add(explicitDir);

            string envDir = Environment.GetEnvironmentVariable("TOUCHWIN_PRO_DIR");
            if (!string.IsNullOrWhiteSpace(envDir))
                candidates.Add(envDir);

            string envExe = Environment.GetEnvironmentVariable("TOUCHWIN_PRO_EXE");
            if (!string.IsNullOrWhiteSpace(envExe) && File.Exists(envExe))
                candidates.Add(Path.GetDirectoryName(envExe));

            // Scan Windows Uninstall registry keys (prefer latest version)
            var regHits = new List<(string Version, string Dir)>();
            foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                foreach (string subKey in new[]
                {
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                    @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
                })
                {
                    try
                    {
                        using (var uk = root.OpenSubKey(subKey))
                        {
                            if (uk == null) continue;
                            foreach (string name in uk.GetSubKeyNames())
                            {
                                using (var sk = uk.OpenSubKey(name))
                                {
                                    string disp = sk?.GetValue("DisplayName")?.ToString() ?? "";
                                    if (disp.IndexOf("TouchWin Pro", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        string ver = sk?.GetValue("DisplayVersion")?.ToString() ?? "";
                                        string loc = sk?.GetValue("InstallLocation")?.ToString() ?? "";
                                        if (!string.IsNullOrWhiteSpace(loc))
                                            regHits.Add((ver, loc));
                                        string icon = (sk?.GetValue("DisplayIcon")?.ToString() ?? "").Trim('"');
                                        if (File.Exists(icon))
                                            regHits.Add((ver, Path.GetDirectoryName(icon)));
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
            foreach (var hit in regHits.OrderByDescending(x => x.Version, StringComparer.OrdinalIgnoreCase))
                candidates.Add(hit.Dir);

            foreach (string drive in new[] { "D", "C", "E", "F", "G" })
            {
                candidates.Add(drive + @":\TouchWin Pro");
                candidates.Add(drive + @":\Xinje\TouchWin Pro");
                candidates.Add(drive + @":\信捷\TouchWin Pro");
                candidates.Add(drive + @":\Program Files (x86)\Xinje\TouchWin Pro");
                candidates.Add(drive + @":\Program Files\Xinje\TouchWin Pro");
            }

            foreach (string c in candidates)
            {
                if (string.IsNullOrWhiteSpace(c)) continue;
                try
                {
                    string full = Path.GetFullPath(c.Trim().Trim('"')).TrimEnd('\\');
                    if (File.Exists(Path.Combine(full, "Hmi.exe")) &&
                        File.Exists(Path.Combine(full, "Hmi.Project.dll")) &&
                        File.Exists(Path.Combine(full, "FileModule.dll")))
                    {
                        return full;
                    }
                }
                catch { }
            }

            return null;
        }

        public static List<TouchWinProTemplateInfo> ListTemplates(string twProDir)
        {
            var result = new List<TouchWinProTemplateInfo>();
            string tplRoot = Path.Combine(twProDir, "HMI", "Template");
            if (!Directory.Exists(tplRoot)) return result;

            foreach (string resDir in Directory.GetDirectories(tplRoot))
            {
                string folder = Path.GetFileName(resDir);
                int w = 0, h = 0;
                var parts = folder.ToLowerInvariant().Replace("h", "").Split('x');
                if (parts.Length == 2)
                {
                    int.TryParse(parts[0], out w);
                    int.TryParse(parts[1], out h);
                }

                foreach (string file in Directory.GetFiles(resDir, "*.xjtmp"))
                {
                    string fn = Path.GetFileNameWithoutExtension(file);
                    result.Add(new TouchWinProTemplateInfo
                    {
                        Resolution = folder,
                        Width = w,
                        Height = h,
                        TemplatePath = file,
                        Variant = fn
                    });
                }
            }

            return result.OrderBy(t => t.Width).ThenBy(t => t.Height).ThenBy(t => t.Variant).ToList();
        }
    }
}
