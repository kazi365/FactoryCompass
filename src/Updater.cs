using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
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

        static string Field(string json, string key) {
            var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!m.Success) return "";
            return Regex.Unescape(m.Groups[1].Value);
        }

        static long LongField(string json, string key) {
            var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*(\\d+)");
            long v;
            return m.Success && long.TryParse(m.Groups[1].Value, out v) ? v : 0;
        }

        internal static UpdateManifest Parse(string json) {
            if (string.IsNullOrEmpty(json) || json.Length > 65536) return null;
            var info = new UpdateManifest {
                Version = Field(json, "version").Trim(),
                DllUrl = Field(json, "dll_url").Trim(),
                DllSha256 = Field(json, "dll_sha256").Trim().ToLowerInvariant(),
                DllSize = LongField(json, "dll_size"),
                PageUrl = Field(json, "page_url").Trim(),
                Notes = Field(json, "notes").Trim()
            };
            return string.IsNullOrEmpty(info.Version) ? null : info;
        }

        internal static bool IsNewer(string remote, string current) {
            System.Version rv, cv;
            if (!System.Version.TryParse(remote, out rv) || !System.Version.TryParse(current, out cv)) return false;
            return rv > cv;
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

    public sealed partial class Assistant {
        internal const string PluginVersion = "0.1.1";
        internal const string DefaultFeedUrl = "https://42.193.243.223/factorycompass/latest.json";
        internal const string DefaultDownloadPage = "https://42.193.243.223/factorycompass/";

        ConfigEntry<bool> autoCheckUpdate;
        ConfigEntry<string> updateFeedUrl;

        enum UpdatePhase { Idle, Checking, UpToDate, Available, Downloading, Ready, Failed }
        UpdatePhase updatePhase = UpdatePhase.Idle;
        UpdateManifest remoteUpdate;
        string updateMessage = "";
        string pendingDllPath = "";
        string targetDllPath = "";
        bool swapLaunched;

        void InitUpdater() {
            autoCheckUpdate = Config.Bind("Update", "AutoCheck", true, "启动游戏时静默检查新版本");
            updateFeedUrl = Config.Bind("Update", "FeedUrl", DefaultFeedUrl, "在线更新源地址（HTTPS）");
            Application.quitting += FlushPendingUpdate;
            CleanupStalePending();
            if (autoCheckUpdate.Value) StartCoroutine(CheckUpdateRoutine(true));
        }

        void CleanupStalePending() {
            try {
                string loc = typeof(Assistant).Assembly.Location;
                if (string.IsNullOrEmpty(loc)) return;
                string pending = loc + ".pending";
                if (!File.Exists(pending)) return;
                if (UpdateManifest.Sha256Hex(File.ReadAllBytes(pending)) == UpdateManifest.Sha256Hex(File.ReadAllBytes(loc))) {
                    File.Delete(pending);
                }
            } catch { }
        }

        void TriggerUpdateAction() {
            if (updatePhase == UpdatePhase.Checking || updatePhase == UpdatePhase.Downloading) return;
            if (updatePhase == UpdatePhase.Available && remoteUpdate != null) {
#if THUNDERSTORE_BUILD
                string page = UpdateManifest.AllowedUrl(remoteUpdate.PageUrl) ? remoteUpdate.PageUrl : DefaultDownloadPage;
                Application.OpenURL(page);
                Alert("已打开下载页，更新 v" + remoteUpdate.Version + " 请通过包管理器或网页安装。");
#else
                StartCoroutine(DownloadUpdateRoutine(remoteUpdate));
#endif
                return;
            }
            if (updatePhase == UpdatePhase.Ready) {
                Alert("v" + (remoteUpdate != null ? remoteUpdate.Version : "") + " 已下载并校验通过，重启游戏后自动生效。");
                return;
            }
            StartCoroutine(CheckUpdateRoutine(false));
        }

        IEnumerator CheckUpdateRoutine(bool silent) {
            if (silent) yield return new WaitForSecondsRealtime(2.0f);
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
                    if (!silent) Alert("发现新版本 v" + manifest.Version + "，再次点击可在线更新。");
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
                    string pending = loc + ".pending";
                    File.WriteAllBytes(pending, data);
                    pendingDllPath = pending;
                    targetDllPath = loc;
                    updatePhase = UpdatePhase.Ready;
                    Dirty();
                    Logger.LogInfo("Downloaded verified update v" + manifest.Version + " to " + pending);
                    Alert("v" + manifest.Version + " 已下载并校验通过！退出并重启游戏后自动生效。");
                } catch (Exception ex) {
                    Logger.LogWarning("Save pending update failed: " + ex.Message);
                    updatePhase = UpdatePhase.Available; Dirty(); Alert("写入更新文件失败：" + ex.Message);
                }
            }
        }
#endif

        void FlushPendingUpdate() {
            if (swapLaunched || string.IsNullOrEmpty(pendingDllPath) || string.IsNullOrEmpty(targetDllPath)) return;
            if (!File.Exists(pendingDllPath)) return;
            swapLaunched = true;
            try {
                string args = "/c ping 127.0.0.1 -n 4 >nul & move /y \"" + pendingDllPath + "\" \"" + targetDllPath + "\"";
                var psi = new ProcessStartInfo("cmd.exe", args) {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                Process.Start(psi);
            } catch (Exception ex) {
                Logger.LogWarning("Schedule pending update swap failed: " + ex.Message);
            }
        }

        void RenderUpdateBadge() {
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
                    label = "发现 v" + remoteUpdate.Version + " · 点此更新";
                    style = 1;
                    tip = string.IsNullOrEmpty(updateMessage) ? "点击在线下载并校验更新" : "v" + remoteUpdate.Version + "：" + updateMessage;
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
                case UpdatePhase.Failed:
                    label = "更新检查失败 · 重试";
                    break;
                default:
                    label = "v" + PluginVersion + " · 检查更新";
                    break;
            }
            var btn = ButtonAt(body, label, 240, 14, 248, 30, TriggerUpdateAction, style, 12);
            HintOn(btn, tip);
        }
    }
}
