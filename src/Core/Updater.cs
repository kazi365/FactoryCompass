using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Networking;

namespace FactoryCompass {
    internal sealed class UpdateManifest {
        internal string Version = "";
        internal string DllUrl = "";
        internal string DllSha256 = "";
        internal long DllSize;
        internal string PageUrl = "";
        internal string Notes = "";

        internal static string NormalizeVersion(string raw) {
            string text = (raw ?? "").Trim();
            if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase)) text = text.Substring(1);
            System.Version number;
            if (text.Length > 40 || !System.Version.TryParse(text, out number) || number.Build < 0) return "";
            return number.ToString(number.Revision > 0 ? 4 : 3);
        }

        static string TextField(JObject obj, string name) {
            var token = obj[name];
            if (token == null || token.Type == JTokenType.Null) return "";
            if (token.Type != JTokenType.String) throw new JsonException("Expected string: " + name);
            return ((string)token).Trim();
        }

        internal static UpdateManifest Parse(string json) {
            if (string.IsNullOrWhiteSpace(json) || json.Length > 65536) return null;
            try {
                using (var reader = new JsonTextReader(new StringReader(json.TrimStart('\uFEFF')))) {
                    reader.DateParseHandling = DateParseHandling.None;
                    reader.MaxDepth = 16;
                    var obj = JObject.Load(reader, new JsonLoadSettings {
                        DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
                    });
                    if (reader.Read()) return null;
                    var version = NormalizeVersion(TextField(obj, "version"));
                    if (version == "") return null;
                    long size = 0;
                    if (obj["dll_size"] != null && (obj["dll_size"].Type != JTokenType.Integer ||
                        !long.TryParse(obj["dll_size"].ToString(), out size) || size < 0)) return null;
                    return new UpdateManifest {
                        Version = version, DllUrl = TextField(obj, "dll_url"),
                        DllSha256 = TextField(obj, "dll_sha256").ToLowerInvariant(), DllSize = size,
                        PageUrl = TextField(obj, "page_url"), Notes = TextField(obj, "notes")
                    };
                }
            } catch (JsonException) { return null; }
              catch (FormatException) { return null; }
              catch (OverflowException) { return null; }
              catch (ArgumentException) { return null; }
        }

        internal static bool IsNewer(string remote, string current) {
            System.Version rv, cv;
            return System.Version.TryParse(NormalizeVersion(remote), out rv) &&
                   System.Version.TryParse(NormalizeVersion(current), out cv) && rv > cv;
        }

        internal static bool AllowedUrl(string url) {
            Uri u;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            if (!string.Equals(u.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
            string host = u.Host.ToLowerInvariant();
            return host == "42.193.243.223" || host == "github.com" || host.EndsWith(".githubusercontent.com");
        }

        internal static string Sha256Hex(byte[] data) {
            using (var sha = SHA256.Create()) {
                var hash = sha.ComputeHash(data);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }

#if !THUNDERSTORE_BUILD
    // The store build does not download, resume, or replace plugins.
    internal static class UpdateFiles {
        internal static string Hash(string path) {
            return UpdateManifest.Sha256Hex(File.ReadAllBytes(path));
        }

        static void CheckIdentity(string path, string version) {
            var assembly = System.Reflection.AssemblyName.GetAssemblyName(path);
            if (assembly.Name != "FactoryCompass" || UpdateManifest.NormalizeVersion(assembly.Version.ToString()) != version)
                throw new InvalidDataException("插件名称或程序集版本不符");
        }

        static void Write(string file, byte[] contents) {
            string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllBytes(tmp, contents);
                if (File.Exists(file)) File.Replace(tmp, file, null);
                else File.Move(tmp, file);
            } finally {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        internal static string Stage(string target, UpdateManifest info, byte[] data) {
            if (!string.Equals(Path.GetFileName(target), "FactoryCompass.dll", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("插件文件名不符，请手动更新");
            if (data.Length < 65536 || data.Length > 5 * 1024 * 1024 ||
                (info.DllSize > 0 && info.DllSize != data.Length) || UpdateManifest.Sha256Hex(data) != info.DllSha256)
                throw new InvalidDataException("更新文件校验未通过");
            string old = Hash(target);
            string pending = target + ".pending";
            Write(pending, data);
            CheckIdentity(pending, info.Version);
            Write(pending + ".info", Encoding.UTF8.GetBytes(info.Version + "\n" + info.DllSha256 + "\n" + old));
            return old;
        }

        // A previous exit may have been interrupted or the plugin still locked.
        // Never install untracked files or replace a manually changed installation.
        internal static UpdateManifest Recover(string target, string current, out string old) {
            old = "";
            string pending = target + ".pending", record = pending + ".info";
            if (!File.Exists(pending) && !File.Exists(record)) return null;
            old = Hash(target);
            if (File.Exists(pending) && new FileInfo(pending).Length <= 5 * 1024 * 1024 && Hash(pending) == old) {
                File.Delete(pending);
                if (File.Exists(record)) File.Delete(record);
                return null;
            }
            if (!File.Exists(record) || new FileInfo(record).Length > 512)
                throw new InvalidDataException("缺少有效更新记录，请重新检查更新");
            var lines = File.ReadAllLines(record);
            if (lines.Length != 3) throw new InvalidDataException("更新记录不完整");
            if (!File.Exists(pending) && lines[1] == old) {
                File.Delete(record);
                return null;
            }
            if (!File.Exists(pending) || new FileInfo(pending).Length > 5 * 1024 * 1024 ||
                old != lines[2] || !UpdateManifest.IsNewer(lines[0], current) || Hash(pending) != lines[1])
                throw new InvalidDataException("上次更新未完成或文件已变更，请重新检查更新");
            CheckIdentity(pending, lines[0]);
            return new UpdateManifest { Version = lines[0], DllSha256 = lines[1] };
        }

        // Pass path and digests as data. Do not interpolate a user path into shell code.
        // File.Replace keeps the original DLL as a rollback copy on the same volume.
        const string SwapCommand = @"
$ErrorActionPreference = 'Stop'
try { $parent = [Diagnostics.Process]::GetProcessById([int]$env:FC_PARENT) }
catch [ArgumentException] { $parent = $null }
function Get-UpdateFileDigest([string]$path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes($path))).Replace('-','') }
    finally { $sha.Dispose() }
}
if ($parent -and !$parent.WaitForExit(120000)) { exit 2 }
$file = $env:FC_FILE
$next = $file + '.pending'
for ($i = 0; $i -lt 12; $i++) {
    try {
        if ((Get-UpdateFileDigest $file) -ne $env:FC_BASE) { exit 3 }
        if ((Get-UpdateFileDigest $next) -ne $env:FC_NEXT) { exit 4 }
        [IO.File]::Replace($next, $file, $file + '.previous')
        exit 0
    } catch {
        [Threading.Thread]::Sleep(500)
    }
}
exit 5";
        internal static Process LaunchSwap(int pid, string target, string old, string next) {
            var exe = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            var psi = new ProcessStartInfo(exe, "-NoProfile -NonInteractive -Command \"" + SwapCommand + "\"") {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
            };
            psi.EnvironmentVariables["FC_PARENT"] = pid.ToString();
            psi.EnvironmentVariables["FC_FILE"] = target;
            psi.EnvironmentVariables["FC_BASE"] = old;
            psi.EnvironmentVariables["FC_NEXT"] = next;
            return Process.Start(psi);
        }
    }
#endif

    public sealed partial class Assistant {
        internal const string PluginVersion = "0.5.0";
        internal const string DefaultFeedUrl = "https://42.193.243.223/factorycompass/latest.json";
        internal const string DefaultDownloadPage = "https://42.193.243.223/factorycompass/";

        ConfigEntry<bool> autoCheckUpdate;
        ConfigEntry<string> updateFeedUrl;

        enum UpdatePhase { Idle, Checking, UpToDate, Available, Downloading, Ready, Retry, Failed }
        UpdatePhase updatePhase = UpdatePhase.Idle;
        UpdateManifest remoteUpdate;
        string updateMessage = "";
#if !THUNDERSTORE_BUILD
        string originalHash = "";
        bool swapLaunched;
#endif

        void InitUpdater() {
            autoCheckUpdate = Config.Bind("Update", "AutoCheck", true, "启动游戏时静默检查新版本");
            updateFeedUrl = Config.Bind("Update", "FeedUrl", DefaultFeedUrl, "在线更新源地址（HTTPS）");
#if !THUNDERSTORE_BUILD
            Application.quitting += FlushPendingUpdate;
            try {
                string loc = typeof(Assistant).Assembly.Location;
                if (!string.IsNullOrEmpty(loc)) {
                    var pending = UpdateFiles.Recover(loc, PluginVersion, out originalHash);
                    if (pending != null) {
                        remoteUpdate = pending;
                        updatePhase = UpdatePhase.Retry;
                        Logger.LogWarning("Previous update not applied. Click to retry v" + pending.Version);
                        return;
                    }
                }
            } catch (Exception ex) {
                updateMessage = ex.Message;
                updatePhase = UpdatePhase.Failed;
                Logger.LogWarning("Previous update could not be verified: " + ex.Message);
                return;
            }
#endif
            if (autoCheckUpdate.Value) StartCoroutine(RunUpdate(CheckUpdateRoutine(true), true));
        }

        // Handle exceptions from request construction, response parsing and IO.
        // Yield outside the try/catch so a failed coroutine never leaves a busy badge.
        IEnumerator RunUpdate(IEnumerator routine, bool silent) {
            using (routine as IDisposable) {
                while (true) {
                    object value;
                    try {
                        if (!routine.MoveNext()) break;
                        value = routine.Current;
                    } catch (Exception ex) {
                        updatePhase = silent ? UpdatePhase.Idle : UpdatePhase.Failed;
                        updateMessage = "更新失败，请重试";
                        Logger.LogWarning("Update failed: " + ex.Message);
                        Dirty();
                        if (!silent) Alert(updateMessage);
                        break;
                    }
                    yield return value;
                }
            }
        }

        void TriggerUpdateAction() {
            if (updatePhase == UpdatePhase.Checking || updatePhase == UpdatePhase.Downloading) return;
            if (updatePhase == UpdatePhase.Available && remoteUpdate != null) {
#if THUNDERSTORE_BUILD
                string page = UpdateManifest.AllowedUrl(remoteUpdate.PageUrl) ? remoteUpdate.PageUrl : DefaultDownloadPage;
                Application.OpenURL(page);
                Alert("已打开下载页，更新 v" + remoteUpdate.Version + " 请通过包管理器或网页安装。");
#else
                StartCoroutine(RunUpdate(DownloadUpdateRoutine(remoteUpdate), false));
#endif
                return;
            }
#if !THUNDERSTORE_BUILD
            if (updatePhase == UpdatePhase.Retry) {
                updatePhase = UpdatePhase.Ready;
                Dirty();
                Alert("已安排退出时重试，文件替换前会再次核对校验码。");
                return;
            }
#endif
            if (updatePhase == UpdatePhase.Ready) {
                Alert("v" + (remoteUpdate != null ? remoteUpdate.Version : "") + " 已下载并校验通过，重启游戏后自动生效。");
                return;
            }
            StartCoroutine(RunUpdate(CheckUpdateRoutine(false), false));
        }

        IEnumerator CheckUpdateRoutine(bool silent) {
            if (silent) {
                yield return new WaitForSecondsRealtime(2.0f);
                if (updatePhase != UpdatePhase.Idle) yield break;
            }
            string url = updateFeedUrl != null && !string.IsNullOrEmpty(updateFeedUrl.Value) ? updateFeedUrl.Value.Trim() : DefaultFeedUrl;
            if (!UpdateManifest.AllowedUrl(url)) {
                if (!silent) { updatePhase = UpdatePhase.Failed; updateMessage = "更新源仅支持 HTTPS"; Dirty(); Alert("更新源地址无效（仅支持受信任的 HTTPS 源）"); }
                yield break;
            }
            updatePhase = UpdatePhase.Checking;
            updateMessage = "";
            if (!silent) Dirty();

            using (var req = UnityWebRequest.Get(url)) {
                req.timeout = silent ? 5 : 10;
                yield return req.SendWebRequest();
                bool err = req.result != UnityWebRequest.Result.Success || req.responseCode != 200;
                if (err) {
                    Logger.LogInfo("Update check skipped: " + req.error + " (" + req.responseCode + ")");
                    updatePhase = silent ? UpdatePhase.Idle : UpdatePhase.Failed;
                    updateMessage = "检查更新失败";
                    if (!silent) { Dirty(); Alert("未能连接更新服务器，可稍后重试。"); }
                    yield break;
                }
                var manifest = UpdateManifest.Parse(req.downloadHandler.text);
                if (manifest == null) {
                    updatePhase = silent ? UpdatePhase.Idle : UpdatePhase.Failed;
                    updateMessage = "更新清单格式无效";
                    if (!silent) { Dirty(); Alert("更新清单解析失败。"); }
                    yield break;
                }
                if (UpdateManifest.IsNewer(manifest.Version, PluginVersion)) {
                    remoteUpdate = manifest;
                    updatePhase = UpdatePhase.Available;
                    updateMessage = manifest.Notes;
                    Logger.LogInfo("Factory Compass update available: v" + manifest.Version);
                    Dirty();
#if THUNDERSTORE_BUILD
                    if (!silent) Alert("发现新版本 v" + manifest.Version + "，请通过包管理器更新。");
#else
                    if (!silent) Alert("发现新版本 v" + manifest.Version + "，再次点击可在线更新。");
#endif
                } else {
                    remoteUpdate = manifest;
                    updatePhase = silent ? UpdatePhase.Idle : UpdatePhase.UpToDate;
                    if (!silent) { Dirty(); Alert("当前已是最新版本 v" + PluginVersion + "。"); }
                }
            }
        }

#if !THUNDERSTORE_BUILD
        IEnumerator DownloadUpdateRoutine(UpdateManifest manifest) {
            if (!UpdateManifest.AllowedUrl(manifest.DllUrl) || manifest.DllSha256.Length != 64) {
                updatePhase = UpdatePhase.Failed; Dirty(); Alert("更新链接或校验码无效，已中止。"); yield break;
            }
            string loc = typeof(Assistant).Assembly.Location;
            if (string.IsNullOrEmpty(loc) || !File.Exists(loc)) {
                Application.OpenURL(UpdateManifest.AllowedUrl(manifest.PageUrl) ? manifest.PageUrl : DefaultDownloadPage);
                Alert("未能定位插件路径，已为你打开下载页。");
                yield break;
            }

            updatePhase = UpdatePhase.Downloading;
            Dirty();
            Alert("正在从国内服务器下载 v" + manifest.Version + " …");

            using (var req = UnityWebRequest.Get(manifest.DllUrl)) {
                req.timeout = 25;
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success || req.responseCode != 200) {
                    updatePhase = UpdatePhase.Available; Dirty(); Alert("下载失败：" + req.error); yield break;
                }
                byte[] data = req.downloadHandler.data;
                if (data == null || data.Length < 65536 || data.Length > 5 * 1024 * 1024 || data[0] != (byte)'M' || data[1] != (byte)'Z') {
                    updatePhase = UpdatePhase.Available; Dirty(); Alert("下载的文件不完整，已取消更新。"); yield break;
                }
                if (manifest.DllSize > 0 && data.Length != manifest.DllSize) {
                    updatePhase = UpdatePhase.Available; Dirty(); Alert("文件大小不匹配，已取消更新。"); yield break;
                }
                string actual = UpdateManifest.Sha256Hex(data);
                if (!string.Equals(actual, manifest.DllSha256, StringComparison.OrdinalIgnoreCase)) {
                    Logger.LogWarning("Update SHA-256 mismatch: expected " + manifest.DllSha256 + ", got " + actual);
                    updatePhase = UpdatePhase.Available; Dirty(); Alert("SHA-256 校验未通过，已拒绝写入。"); yield break;
                }
                try {
                    originalHash = UpdateFiles.Stage(loc, manifest, data);
                    updatePhase = UpdatePhase.Ready;
                    Dirty();
                    Logger.LogInfo("Downloaded verified update v" + manifest.Version);
                    Alert("v" + manifest.Version + " 已下载并校验通过！退出并重启游戏后自动生效。");
                } catch (Exception ex) {
                    Logger.LogWarning("Save pending update failed: " + ex.Message);
                    updatePhase = UpdatePhase.Available; Dirty(); Alert("写入更新文件失败：" + ex.Message);
                }
            }
        }
#endif

        void FlushPendingUpdate() {
#if !THUNDERSTORE_BUILD
            if (swapLaunched || updatePhase != UpdatePhase.Ready || remoteUpdate == null) return;
            try {
                using (var parent = Process.GetCurrentProcess())
                using (var helper = UpdateFiles.LaunchSwap(parent.Id, typeof(Assistant).Assembly.Location,
                                                          originalHash, remoteUpdate.DllSha256)) {
                    swapLaunched = helper != null;
                }
            } catch (Exception ex) {
                Logger.LogWarning("Schedule pending update swap failed: " + ex.Message);
            }
#endif
        }

        void RenderUpdateBadge(float x, float y, float w) {
            string label;
            int style = 5;
            string tip = "从腾讯云镜像检查新版本（" + DefaultDownloadPage + "）";
            switch (updatePhase) {
                case UpdatePhase.Checking:
                    label = "检查更新中…";
                    break;
                case UpdatePhase.UpToDate:
                    label = "已是最新 v" + PluginVersion;
                    break;
                case UpdatePhase.Available:
#if THUNDERSTORE_BUILD
                    label = "发现 v" + remoteUpdate.Version + " · 下载页";
                    style = 1;
                    tip = "在包管理器中更新，点击打开下载页";
#else
                    label = "发现 v" + remoteUpdate.Version + " · 点此更新";
                    style = 1;
                    tip = string.IsNullOrEmpty(updateMessage) ? "点击在线下载并校验更新" : "v" + remoteUpdate.Version + "：" + updateMessage;
#endif
                    break;
                case UpdatePhase.Downloading:
                    label = "下载更新中…";
                    style = 1;
                    break;
                case UpdatePhase.Ready:
                    label = "v" + remoteUpdate.Version + " 已就绪 · 重启生效";
                    style = 2;
                    tip = "已完成 SHA-256 校验，退出并重新打开游戏后自动替换为新版";
                    break;
                case UpdatePhase.Retry:
                    label = "更新未生效 · 点击重试";
                    style = 1;
                    tip = "已核对上次的更新文件，点击后将在退出时重试安装 v" + remoteUpdate.Version;
                    break;
                case UpdatePhase.Failed:
                    label = "更新检查失败 · 重试";
                    tip = string.IsNullOrEmpty(updateMessage) ? "点击重新检查更新" : updateMessage;
                    break;
                default:
                    label = "v" + PluginVersion + " · 检查更新";
                    break;
            }
            var btn = ButtonAt(frame, label, x, y, w, 30, TriggerUpdateAction, style, 12);
            HintOn(btn, tip);
        }
    }
}
