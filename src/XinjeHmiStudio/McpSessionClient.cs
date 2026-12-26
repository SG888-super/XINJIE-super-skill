using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace XinjeHmiStudio
{
    /// <summary>
    /// Persistent JSON-RPC client talking to local xinje-touchwinpro-mcp.exe over UTF-8 stdio.
    /// Zero third-party DLL dependencies; reuses 100% of the validated TouchWin Pro MCP engine.
    /// </summary>
    public sealed class McpSessionClient : IDisposable
    {
        private readonly string _mcpExePath;
        private Process _proc;
        private readonly object _sync = new object();
        private int _nextId = 1;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public string McpExePath => _mcpExePath;

        public McpSessionClient(string mcpExePath = null)
        {
            _mcpExePath = ResolveMcpExe(mcpExePath);
            if (string.IsNullOrEmpty(_mcpExePath) || !File.Exists(_mcpExePath))
                throw new FileNotFoundException("未找到底层引擎 xinje-touchwinpro-mcp.exe，请先运行 scripts\\build-workers.ps1 构建。");
        }

        public static string ResolveMcpExe(string explicitPath = null)
        {
            if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
                return Path.GetFullPath(explicitPath);

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDir, "xinje-touchwinpro-mcp.exe"),
                Path.GetFullPath(Path.Combine(baseDir, "..", "touchwinpro", "xinje-touchwinpro-mcp.exe")),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "publish", "touchwinpro", "xinje-touchwinpro-mcp.exe")),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "publish", "touchwinpro", "xinje-touchwinpro-mcp.exe")),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "publish", "touchwinpro", "xinje-touchwinpro-mcp.exe"))
            };
            foreach (var c in candidates)
            {
                if (File.Exists(c)) return c;
            }
            return null;
        }

        private void EnsureStarted()
        {
            if (_proc != null && !_proc.HasExited) return;

            var psi = new ProcessStartInfo
            {
                FileName = _mcpExePath,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            _proc = Process.Start(psi);
            if (_proc == null) throw new InvalidOperationException("无法启动 xinje-touchwinpro-mcp.exe。");
            // Drain stderr asynchronously so child never deadlocks on log4net warnings
            _proc.ErrorDataReceived += (s, e) => { };
            _proc.BeginErrorReadLine();
        }

        public Dictionary<string, object> CallTool(string toolName, Dictionary<string, object> arguments)
        {
            lock (_sync)
            {
                EnsureStarted();
                int reqId = _nextId++;
                var req = new Dictionary<string, object>
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = reqId,
                    ["method"] = "tools/call",
                    ["params"] = new Dictionary<string, object>
                    {
                        ["name"] = toolName,
                        ["arguments"] = arguments ?? new Dictionary<string, object>()
                    }
                };
                string payload = _json.Serialize(req);
                byte[] bytes = Encoding.UTF8.GetBytes(payload + "\n");
                _proc.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                _proc.StandardInput.BaseStream.Flush();

                string line;
                while ((line = _proc.StandardOutput.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length == 0 || !line.StartsWith("{")) continue;
                    var env = _json.Deserialize<Dictionary<string, object>>(line);
                    if (env == null) continue;
                    if (env.TryGetValue("error", out var errObj) && errObj is Dictionary<string, object> errDict)
                        throw new InvalidOperationException(GetStr(errDict, "message", "MCP 调用返回错误"));

                    if (env.TryGetValue("result", out var resObj) && resObj is Dictionary<string, object> resDict)
                    {
                        if (resDict.TryGetValue("content", out var cntObj) && cntObj is System.Collections.IList cntArr && cntArr.Count > 0 &&
                            cntArr[0] is Dictionary<string, object> first && first.TryGetValue("text", out var txtObj))
                        {
                            string innerJson = txtObj?.ToString() ?? "{}";
                            var parsed = _json.Deserialize<Dictionary<string, object>>(innerJson);
                            if (parsed != null && parsed.TryGetValue("ok", out var okVal) && okVal is bool b && !b)
                                throw new InvalidOperationException(GetStr(parsed, "error", $"工具 {toolName} 执行失败"));
                            return parsed ?? new Dictionary<string, object>();
                        }
                    }
                }
                throw new IOException("底层引擎 xinje-touchwinpro-mcp.exe 意外退出。");
            }
        }

        public static string GetStr(Dictionary<string, object> d, string key, string def = "")
        {
            if (d == null || !d.TryGetValue(key, out var v) || v == null) return def;
            return v.ToString();
        }

        public static int GetInt(Dictionary<string, object> d, string key, int def = 0)
        {
            if (d == null || !d.TryGetValue(key, out var v) || v == null) return def;
            try { return Convert.ToInt32(v); } catch { return def; }
        }

        public static double GetDouble(Dictionary<string, object> d, string key, double def = 0.0)
        {
            if (d == null || !d.TryGetValue(key, out var v) || v == null) return def;
            try { return Convert.ToDouble(v); } catch { return def; }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                try
                {
                    if (_proc != null && !_proc.HasExited)
                    {
                        _proc.StandardInput.Close();
                        if (!_proc.WaitForExit(1500)) _proc.Kill();
                    }
                }
                catch { }
                try { _proc?.Dispose(); } catch { }
                _proc = null;
            }
        }
    }
}
