using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace XinjeTouchWinPro.McpServer
{
    internal static class Program
    {
        private static TouchWinProDomainEngine _engine;
        private static AppDomain _domain;
        private static string _twProDir;

        [STAThread]
        private static int Main(string[] args)
        {
            Console.InputEncoding = Encoding.UTF8;
            Console.OutputEncoding = new UTF8Encoding(false);

            string explicitDir = null;
            var cleanArgs = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                if ((args[i] == "--touchwin-pro-dir" || args[i] == "--dir") && i + 1 < args.Length)
                {
                    explicitDir = args[++i];
                }
                else
                {
                    cleanArgs.Add(args[i]);
                }
            }

            _twProDir = TouchWinProLocator.ResolveTouchWinProDir(explicitDir);

            if (cleanArgs.Count == 0 || cleanArgs[0] == "serve")
            {
                RunMcpServer();
                return 0;
            }

            if (cleanArgs[0] == "cli" && cleanArgs.Count >= 2)
            {
                string toolName = cleanArgs[1];
                string argsJson = "{}";
                if (cleanArgs.Count >= 3)
                {
                    string raw = cleanArgs[2];
                    if (raw.StartsWith("@"))
                        argsJson = File.ReadAllText(raw.Substring(1), Encoding.UTF8);
                    else
                        argsJson = raw;
                }
                string output = InvokeTool(toolName, argsJson);
                Console.WriteLine(output);
                return 0;
            }

            Console.Error.WriteLine("Usage:");
            Console.Error.WriteLine("  xinje-touchwinpro-mcp.exe serve [--dir <TouchWin Pro Dir>]");
            Console.Error.WriteLine("  xinje-touchwinpro-mcp.exe cli <tool_name> ['{...}' | @args.json] [--dir <TouchWin Pro Dir>]");
            return 1;
        }

        private static TouchWinProDomainEngine EnsureEngine()
        {
            if (_engine != null) return _engine;
            if (string.IsNullOrEmpty(_twProDir))
                throw new DirectoryNotFoundException("TouchWin Pro installation not found. Set TOUCHWIN_PRO_DIR or pass --dir.");

            string appBase = _twProDir.TrimEnd('\\') + "\\";
            var setup = new AppDomainSetup
            {
                ApplicationBase = appBase,
                ConfigurationFile = Path.Combine(appBase, "Hmi.exe.config"),
                PrivateBinPath = "x86"
            };
            _domain = AppDomain.CreateDomain("TouchWinProHeadless", null, setup);
            _engine = (TouchWinProDomainEngine)_domain.CreateInstanceFromAndUnwrap(
                typeof(TouchWinProDomainEngine).Assembly.Location,
                typeof(TouchWinProDomainEngine).FullName);
            _engine.Initialize(_twProDir);
            return _engine;
        }

        private static string InvokeTool(string toolName, string argsJson)
        {
            try
            {
                var eng = EnsureEngine();
                return eng.ExecuteJson(toolName, argsJson);
            }
            catch (Exception ex)
            {
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                return ser.Serialize(new Dictionary<string, object>
                {
                    ["ok"] = false,
                    ["error"] = ex.Message,
                    ["exceptionType"] = ex.GetType().FullName
                });
            }
        }

        private static void RunMcpServer()
        {
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            string line;
            while ((line = Console.In.ReadLine()) != null)
            {
                line = line.Trim();
                if (line.Length == 0) continue;

                Dictionary<string, object> req;
                try
                {
                    req = ser.Deserialize<Dictionary<string, object>>(line);
                }
                catch
                {
                    continue;
                }
                if (req == null) continue;

                object id = req.ContainsKey("id") ? req["id"] : null;
                string method = req.ContainsKey("method") ? req["method"]?.ToString() : "";
                var pDict = req.ContainsKey("params") ? req["params"] as Dictionary<string, object> : null;

                if (id == null && method.StartsWith("notifications/"))
                    continue;

                object result = null;
                Dictionary<string, object> errObj = null;

                try
                {
                    switch (method)
                    {
                        case "initialize":
                            result = new Dictionary<string, object>
                            {
                                ["protocolVersion"] = "2024-11-05",
                                ["capabilities"] = new Dictionary<string, object> { ["tools"] = new Dictionary<string, object>() },
                                ["serverInfo"] = new Dictionary<string, object>
                                {
                                    ["name"] = "xinje-touchwinpro",
                                    ["version"] = "1.0.0"
                                }
                            };
                            break;

                        case "ping":
                            result = new Dictionary<string, object>();
                            break;

                        case "tools/list":
                            result = new Dictionary<string, object> { ["tools"] = McpToolCatalog.GetTools() };
                            break;

                        case "tools/call":
                            string tName = pDict != null && pDict.ContainsKey("name") ? pDict["name"]?.ToString() : "";
                            string tArgsJson = "{}";
                            if (pDict != null && pDict.ContainsKey("arguments") && pDict["arguments"] != null)
                                tArgsJson = ser.Serialize(pDict["arguments"]);
                            string toolOut = InvokeTool(tName, tArgsJson);
                            result = new Dictionary<string, object>
                            {
                                ["content"] = new object[]
                                {
                                    new Dictionary<string, object> { ["type"] = "text", ["text"] = toolOut }
                                }
                            };
                            break;

                        default:
                            errObj = new Dictionary<string, object> { ["code"] = -32601, ["message"] = "Method not found: " + method };
                            break;
                    }
                }
                catch (Exception ex)
                {
                    errObj = new Dictionary<string, object> { ["code"] = -32000, ["message"] = ex.Message };
                }

                var resp = new Dictionary<string, object>
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = id
                };
                if (errObj != null) resp["error"] = errObj;
                else resp["result"] = result;

                Console.Out.WriteLine(ser.Serialize(resp));
                Console.Out.Flush();
            }
        }
    }
}
