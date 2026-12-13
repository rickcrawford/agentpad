namespace AgentPad.Core
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Nodes;

    public sealed class HookBootstrapResult
    {
        public Int32 UpdatedFiles { get; init; }

        public IReadOnlyList<String> ConfiguredTargets { get; init; } = Array.Empty<String>();

        public String ProfilesDirectory { get; init; } = "";
    }

    /// <summary>
    /// Extracts <c>~/.agentboard/bin</c> runtime scripts on plugin startup and wires agent CLI hooks,
    /// MCP server entries, and visible <c>Downloads/AgentPad/*.lp5</c> profiles when the user runs
    /// the "Setup agent hooks &amp; MCP" action (for standalone Logi Marketplace installs).
    /// </summary>
    public static class HookBootstrap
    {
        private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true, NewLine = "\n" };

        /// <summary>
        /// Safe to run silently on <c>Plugin.Load()</c>: only writes inside <c>~/.agentboard/</c>
        /// (unless <paramref name="exportDownloads"/> is explicitly enabled). Never modifies third-party
        /// config files outside <c>~/.agentboard/</c>.
        /// </summary>
        public static Int32 ExtractRuntimeFiles(
            IReadOnlyDictionary<String, Byte[]> assets,
            String homeDir = null,
            Boolean exportDownloads = false,
            Boolean? isWindowsOverride = null)
        {
            if (assets == null || assets.Count == 0)
            {
                return 0;
            }

            var isWin = isWindowsOverride ?? RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
            var home = ResolveHome(homeDir);
            if (String.IsNullOrEmpty(home))
            {
                return 0;
            }

            var updated = 0;
            var root = Path.Combine(home, ".agentboard");
            var binDir = Path.Combine(root, "bin");
            Directory.CreateDirectory(binDir);
            Directory.CreateDirectory(Path.Combine(root, "slots"));
            Directory.CreateDirectory(Path.Combine(root, "questions"));
            Directory.CreateDirectory(Path.Combine(root, "answers"));
            TrySetOwnerOnlyDir(root, isWin);

            String[] binNames = isWin
                ? new[] { "agent-status.ps1", "agentpad.ps1", "agentpad.cmd", "agentpad-mcp.py" }
                : new[] { "agent-status", "agentpad", "agentpad-mcp.py" };

            foreach (var name in binNames)
            {
                if (assets.TryGetValue(name, out var bytes) && bytes != null)
                {
                    var target = Path.Combine(binDir, name);
                    if (WriteBytesIfChanged(target, bytes))
                    {
                        updated++;
                    }

                    if (!isWin)
                    {
                        TrySetExecutable(target);
                    }
                }
            }

            if (exportDownloads)
            {
                updated += ExportProfilesToDownloads(assets, home, out _);
            }

            return updated;
        }

        /// <summary>
        /// Invoked on explicit user action ("Setup agent hooks &amp; MCP"): extracts runtime scripts,
        /// exports <c>Downloads/AgentPad/*.lp5</c> profiles, and merges hooks + MCP entries into
        /// installed agent CLIs after creating <c>.agentpad.bak</c> backups.
        /// </summary>
        public static HookBootstrapResult ConfigureAgentHooks(
            IReadOnlyDictionary<String, Byte[]> assets,
            String homeDir = null,
            Boolean wireMcp = true,
            Boolean exportDownloads = true,
            Boolean? isWindowsOverride = null)
        {
            var isWin = isWindowsOverride ?? RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
            var home = ResolveHome(homeDir);
            if (String.IsNullOrEmpty(home))
            {
                return new HookBootstrapResult();
            }

            var updated = ExtractRuntimeFiles(assets, home, exportDownloads: false, isWindowsOverride: isWin);
            var profilesDir = "";
            if (exportDownloads && assets != null)
            {
                updated += ExportProfilesToDownloads(assets, home, out profilesDir);
            }

            var binDir = Path.Combine(home, ".agentboard", "bin");
            var hookScript = isWin ? Path.Combine(binDir, "agent-status.ps1") : Path.Combine(binDir, "agent-status");
            String HookCmd(String tool) => isWin
                ? $"powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File \"{hookScript}\" {tool}"
                : $"\"{hookScript}\" {tool}";

            var targets = new List<String>();

            // 1. Claude Code
            var claudeDir = Path.Combine(home, ".claude");
            if (Directory.Exists(claudeDir))
            {
                targets.Add("claude");
                if (MergeStandardHooks(
                    Path.Combine(claudeDir, "settings.json"),
                    HookCmd("claude"),
                    timeout: 5,
                    named: false,
                    new[]
                    {
                        "SessionStart", "UserPromptSubmit", "PreToolUse:*", "PostToolUseFailure:*",
                        "PermissionRequest:*", "PermissionDenied:*", "Notification",
                        "SubagentStart", "SubagentStop", "Stop", "StopFailure", "SessionEnd",
                    }))
                {
                    updated++;
                }
            }

            // 2. Codex CLI
            var codexDir = Path.Combine(home, ".codex");
            if (Directory.Exists(codexDir))
            {
                targets.Add("codex");
                if (MergeStandardHooks(
                    Path.Combine(codexDir, "hooks.json"),
                    HookCmd("codex"),
                    timeout: 5,
                    named: false,
                    new[] { "SessionStart", "UserPromptSubmit", "PreToolUse:*", "Stop" }))
                {
                    updated++;
                }
            }

            // 3. Antigravity CLI (agy)
            var agyMarker = Path.Combine(home, ".gemini", "antigravity-cli");
            var agyHooksFile = Path.Combine(home, ".gemini", "config", "hooks.json");
            if (Directory.Exists(agyMarker) || File.Exists(agyHooksFile))
            {
                targets.Add("agy");
                if (MergeAgyHooks(agyHooksFile, HookCmd("agy")))
                {
                    updated++;
                }
            }

            // 4. Gemini CLI
            var geminiSettings = Path.Combine(home, ".gemini", "settings.json");
            if (File.Exists(geminiSettings))
            {
                targets.Add("gemini");
                if (MergeStandardHooks(
                    geminiSettings,
                    HookCmd("gemini"),
                    timeout: 5000,
                    named: true,
                    new[] { "SessionStart:*", "BeforeAgent:*", "BeforeTool:*", "AfterAgent:*", "Notification:*", "SessionEnd:*" }))
                {
                    updated++;
                }
            }

            // 5. GitHub Copilot (CLI, the GitHub Copilot app, and VS Code agent mode share ~/.copilot/hooks/*.json)
            var copilotHome = String.IsNullOrEmpty(homeDir) ? Environment.GetEnvironmentVariable("COPILOT_HOME") : null;
            var copilotDir = String.IsNullOrEmpty(copilotHome) ? Path.Combine(home, ".copilot") : copilotHome;
            if (Directory.Exists(copilotDir))
            {
                targets.Add("copilot");
                if (WriteCopilotHooks(Path.Combine(copilotDir, "hooks", "agentpad.json"), HookCmd("copilot"), isWin))
                {
                    updated++;
                }
            }

            // 6. MCP registration
            if (wireMcp)
            {
                var claudeMcp = Path.Combine(home, ".claude.json");
                if (Directory.Exists(claudeDir) || File.Exists(claudeMcp))
                {
                    if (!targets.Contains("claude-mcp"))
                    {
                        targets.Add("claude-mcp");
                    }

                    if (MergeMcpConfig(claudeMcp, binDir, isWin))
                    {
                        updated++;
                    }
                }

                foreach (var (label, mcpPath) in new[]
                {
                    ("cursor-mcp", Path.Combine(home, ".cursor", "mcp.json")),
                    ("agy-mcp", Path.Combine(home, ".gemini", "antigravity", "mcp_config.json")),
                })
                {
                    var parent = Path.GetDirectoryName(mcpPath);
                    if ((parent != null && Directory.Exists(parent)) || File.Exists(mcpPath))
                    {
                        targets.Add(label);
                        if (MergeMcpConfig(mcpPath, binDir, isWin))
                        {
                            updated++;
                        }
                    }
                }
            }

            return new HookBootstrapResult
            {
                UpdatedFiles = updated,
                ConfiguredTargets = targets,
                ProfilesDirectory = profilesDir,
            };
        }

        private static String ResolveHome(String homeDir) =>
            String.IsNullOrEmpty(homeDir)
                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                : homeDir;

        private static Int32 ExportProfilesToDownloads(
            IReadOnlyDictionary<String, Byte[]> assets,
            String home,
            out String visibleDir)
        {
            visibleDir = "";
            var downloads = Path.Combine(home, "Downloads");
            var baseDir = Directory.Exists(downloads) ? downloads : home;
            visibleDir = Path.Combine(baseDir, "AgentPad");
            var count = 0;

            foreach (var lp5 in new[] { "AgentPad-Keypad.lp5", "AgentPad-Dialpad.lp5" })
            {
                if (assets.TryGetValue(lp5, out var bytes) && bytes != null)
                {
                    Directory.CreateDirectory(visibleDir);
                    if (WriteBytesIfChanged(Path.Combine(visibleDir, lp5), bytes))
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        private static Boolean MergeStandardHooks(String file, String cmd, Int32 timeout, Boolean named, String[] specs)
        {
            if (!TryReadJsonObject(file, out var root))
            {
                return false;
            }

            if (root["hooks"] is not JsonObject hooksObj)
            {
                hooksObj = new JsonObject();
                root["hooks"] = hooksObj;
            }

            foreach (var spec in specs)
            {
                var colon = spec.IndexOf(':');
                var ev = colon >= 0 ? spec.Substring(0, colon) : spec;
                var matcher = colon >= 0 ? spec.Substring(colon + 1) : null;

                var kept = new JsonArray();
                if (hooksObj[ev] is JsonArray existing)
                {
                    foreach (var item in existing)
                    {
                        if (item != null && !IsOurs(item))
                        {
                            kept.Add(item.DeepClone());
                        }
                    }
                }

                var hookDef = new JsonObject
                {
                    ["type"] = "command",
                    ["command"] = cmd,
                    ["timeout"] = timeout,
                };
                if (named)
                {
                    hookDef["name"] = "agentpad";
                }

                var entry = new JsonObject
                {
                    ["hooks"] = new JsonArray(hookDef),
                };
                if (matcher != null)
                {
                    entry["matcher"] = matcher;
                }

                kept.Add(entry);
                hooksObj[ev] = kept;
            }

            return WriteJsonWithBackup(file, root);
        }

        private static Boolean MergeAgyHooks(String file, String cmd)
        {
            if (!TryReadJsonObject(file, out var root))
            {
                return false;
            }

            JsonObject MakeHook(String ev) => new JsonObject
            {
                ["type"] = "command",
                ["command"] = $"{cmd} {ev}",
                ["timeout"] = 5,
            };

            root["agentpad"] = new JsonObject
            {
                ["enabled"] = true,
                ["SessionStart"] = new JsonArray(MakeHook("SessionStart")),
                ["PreInvocation"] = new JsonArray(MakeHook("PreInvocation")),
                ["Stop"] = new JsonArray(MakeHook("Stop")),
                ["PreToolUse"] = new JsonArray(new JsonObject
                {
                    ["matcher"] = ".*",
                    ["hooks"] = new JsonArray(MakeHook("PreToolUse")),
                }),
                ["PostToolUse"] = new JsonArray(new JsonObject
                {
                    ["matcher"] = ".*",
                    ["hooks"] = new JsonArray(MakeHook("PostToolUse")),
                }),
            };

            return WriteJsonWithBackup(file, root);
        }

        /// <summary>
        /// Copilot reads every file in ~/.copilot/hooks, so AgentPad owns a whole file there instead of merging into a
        /// shared one. Claude-style event names make Copilot send Claude-style payloads (hook_event_name, session_id,
        /// tool_name), which agent-status already understands.
        /// </summary>
        internal static readonly String[] CopilotEvents =
        {
            "SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUseFailure", "Notification",
            "SubagentStart", "SubagentStop", "Stop", "SessionEnd",
        };

        private static Boolean WriteCopilotHooks(String file, String cmd, Boolean isWin)
        {
            var hooks = new JsonObject();
            foreach (var ev in CopilotEvents)
            {
                hooks[ev] = new JsonArray(new JsonObject
                {
                    ["type"] = "command",
                    [isWin ? "powershell" : "bash"] = cmd,
                    ["timeoutSec"] = 5,
                });
            }

            return WriteJsonWithBackup(file, new JsonObject { ["version"] = 1, ["hooks"] = hooks });
        }

        private static Boolean MergeMcpConfig(String file, String binDir, Boolean isWin)
        {
            if (!TryReadJsonObject(file, out var root))
            {
                return false;
            }

            if (root["mcpServers"] is not JsonObject servers)
            {
                servers = new JsonObject();
                root["mcpServers"] = servers;
            }

            if (isWin)
            {
                var ps1 = Path.Combine(binDir, "agentpad.ps1");
                servers["agentpad"] = new JsonObject
                {
                    ["command"] = "powershell.exe",
                    ["args"] = new JsonArray("-NoLogo", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", ps1, "mcp"),
                };
            }
            else
            {
                servers["agentpad"] = new JsonObject
                {
                    ["command"] = Path.Combine(binDir, "agentpad"),
                    ["args"] = new JsonArray("mcp"),
                };
            }

            return WriteJsonWithBackup(file, root);
        }

        private static Boolean IsOurs(JsonNode entry)
        {
            if (entry is not JsonObject entryObj || entryObj["hooks"] is not JsonArray arr)
            {
                return false;
            }

            foreach (var h in arr)
            {
                if (h is JsonObject hObj
                    && hObj["command"] is JsonValue cmdVal
                    && cmdVal.TryGetValue<String>(out var c)
                    && c != null
                    && c.Contains("agent-status", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static Boolean TryReadJsonObject(String file, out JsonObject obj)
        {
            obj = null;
            try
            {
                if (!File.Exists(file))
                {
                    obj = new JsonObject();
                    return true;
                }

                var raw = File.ReadAllText(file, Encoding.UTF8);
                if (String.IsNullOrWhiteSpace(raw))
                {
                    obj = new JsonObject();
                    return true;
                }

                var parsed = JsonNode.Parse(raw);
                if (parsed is JsonObject jo)
                {
                    obj = jo;
                    return true;
                }

                return false;
            }
            catch (Exception)
            {
                // Leave hand-edited or non-JSON files untouched.
                return false;
            }
        }

        private static Boolean WriteJsonWithBackup(String file, JsonObject obj)
        {
            var newText = obj.ToJsonString(PrettyJson) + "\n";
            var oldText = File.Exists(file) ? File.ReadAllText(file, Encoding.UTF8) : "";
            if (String.Equals(oldText, newText, StringComparison.Ordinal))
            {
                return false;
            }

            var parent = Path.GetDirectoryName(file);
            if (!String.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            if (File.Exists(file))
            {
                File.Copy(file, file + ".agentpad.bak", overwrite: true);
            }

            var tmp = file + ".agentpad.tmp." + Guid.NewGuid().ToString("N");
            File.WriteAllText(tmp, newText, new UTF8Encoding(false));
            File.Move(tmp, file, overwrite: true);
            return true;
        }

        private static Boolean WriteBytesIfChanged(String path, Byte[] content)
        {
            if (File.Exists(path))
            {
                var existing = File.ReadAllBytes(path);
                if (existing.AsSpan().SequenceEqual(content))
                {
                    return false;
                }
            }

            var dir = Path.GetDirectoryName(path);
            if (!String.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmp = path + ".tmp." + Guid.NewGuid().ToString("N");
            File.WriteAllBytes(tmp, content);
            File.Move(tmp, path, overwrite: true);
            return true;
        }

        private static void TrySetOwnerOnlyDir(String dir, Boolean isWin)
        {
            if (isWin || OperatingSystem.IsWindows())
            {
                return;
            }

            try
            {
                File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            catch (Exception)
            {
            }
        }

        private static void TrySetExecutable(String path)
        {
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            try
            {
                File.SetUnixFileMode(
                    path,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                    | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                    | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
            catch (Exception)
            {
            }
        }
    }
}
