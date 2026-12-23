using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace UnityMCP.Editor
{
    /// <summary>
    /// Opt-in managed batch worker role for Mano Unity MCP.
    ///
    /// The role is never enabled by an environment variable. It requires a private
    /// launch manifest passed with <c>-manoWorkerManifest &lt;path&gt;</c>, under the
    /// user-scoped Mano worker directory, whose PID, process start time, canonical
    /// project path, installed Unity executable/version, generation, mode and nonce
    /// all match this Editor process. AssetImportWorker processes and ordinary CI
    /// batch jobs (for example <c>-quit</c>/<c>-executeMethod</c>) are refused.
    /// The nonce authenticates every HTTP request while this role is active.
    /// </summary>
    internal static class MCPManagedWorker
    {
        public const string ManifestArgument = "-manoWorkerManifest";
        public const string TokenHeader = "X-Mano-Worker-Token";
        public const string RoleName = "managed-worker";

        private const int MaxManifestWaitMilliseconds = 15000;
        private const double ProcessStartToleranceSeconds = 5.0;
        private const int MinNonceLength = 32;
        private const int MaxNonceLength = 128;

        private const string SessionClaimKey = "ManoManagedWorker.Claim.v1";
        private const int ManifestSchemaVersion = 1;

        public static bool IsManagedWorker { get; private set; }
        public static int Generation { get; private set; }
        public static string Mode { get; private set; } = "";
        public static string ManifestPath { get; private set; } = "";
        public static string ProjectPath { get; private set; } = "";
        public static int PreferredPort { get; private set; }
        public static string UnityExecutable { get; private set; } = "";
        public static string ProcessStartTimeUtc { get; private set; } = "";

        private static string _workerId = "";
        private static string _nonce = "";
        private static string _claim = "";
        private static bool _safeExitScheduled;
        private static double _safeExitAt;
        private static string _safeExitSavedScenes = "";

        private static string WorkerRoot
        {
            get
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local))
                    local = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return Path.Combine(local, "ManoStudio", "ManoUnityMCP", "workers");
            }
        }

        /// <summary>
        /// Called first from MCPBridgeServer's static constructor. Returns true only
        /// for a verified managed batch worker. Any invalid/spoofed manifest fails
        /// closed and leaves IsManagedWorker false.
        /// </summary>
        public static bool TryActivateForBatchLaunch()
        {
            if (IsManagedWorker) return true;
            if (!Application.isBatchMode) return false;

            string manifestArg = FindArgument(ManifestArgument);
            if (string.IsNullOrEmpty(manifestArg))
                return false; // ordinary batch job: never claim a worker role

            try
            {
                if (HasArgument("-quit") || HasArgument("-executeMethod"))
                {
                    Debug.LogWarning("[Mano Worker] Refusing managed role for a batch job with -quit/-executeMethod.");
                    return false;
                }
                if (AssetDatabase.IsAssetImportWorkerProcess())
                {
                    Debug.LogWarning("[Mano Worker] Refusing managed role inside an AssetImportWorker process.");
                    return false;
                }

                string manifestPath = CanonicalPath(manifestArg);
                string root = CanonicalPath(WorkerRoot);
                string rootPrefix = root.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                    ? root
                    : root + Path.DirectorySeparatorChar;
                if (!manifestPath.StartsWith(rootPrefix, PathComparison))
                {
                    Debug.LogError("[Mano Worker] Launch manifest must live under the private worker directory.");
                    return false;
                }

                Dictionary<string, object> manifest = WaitForManifest(manifestPath);
                if (manifest == null)
                {
                    Debug.LogError("[Mano Worker] Launch manifest was not available; refusing managed role.");
                    return false;
                }

                if (!ValidateManifest(manifest, manifestPath, out string nonce, out string claim, out string error))
                {
                    Debug.LogError("[Mano Worker] Launch manifest rejected: " + error);
                    return false;
                }

                string currentProject = CanonicalPath(GetProjectPath());
                string manifestProject = CanonicalPath(GetString(manifest, "projectPath"));
                if (!string.Equals(currentProject, manifestProject, PathComparison))
                {
                    Debug.LogError("[Mano Worker] Manifest project path does not match this Editor process.");
                    return false;
                }

                // The manifest may only be claimed inside its launch window. After a
                // domain reload in the same Editor process, SessionState carries the
                // exact claim (including nonce hash, PID, start time and generation);
                // a different process must never inherit a stale claim.
                string priorClaim = SessionState.GetString(SessionClaimKey, "");
                if (!string.Equals(priorClaim, claim, StringComparison.Ordinal))
                {
                    if (!ValidateLaunchWindow(manifest, out error))
                    {
                        Debug.LogError("[Mano Worker] Launch window rejected: " + error);
                        return false;
                    }
                    SessionState.SetString(SessionClaimKey, claim);
                    Debug.Log($"[Mano Worker] Claimed managed worker role (generation {GetLong(manifest, "generation", 0)}).");
                }

                IsManagedWorker = true;
                Generation = (int)GetLong(manifest, "generation", 0);
                Mode = GetString(manifest, "mode");
                ManifestPath = manifestPath;
                ProjectPath = currentProject;
                PreferredPort = (int)GetLong(manifest, "preferredPort", 0);
                if (PreferredPort < 0 || PreferredPort > 65535) PreferredPort = 0;
                UnityExecutable = CanonicalPath(EditorApplication.applicationPath);
                ProcessStartTimeUtc = ProcessStartTimeUtcOfCurrentProcess();
                _nonce = nonce;
                _claim = claim;
                _workerId = Sha256Hex("mano-worker|" + claim).Substring(0, 16);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError("[Mano Worker] Managed role activation failed: " + ex.Message);
                IsManagedWorker = false;
                _nonce = "";
                return false;
            }
        }

        private static Dictionary<string, object> WaitForManifest(string manifestPath)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    if (File.Exists(manifestPath))
                    {
                        string text = File.ReadAllText(manifestPath, Encoding.UTF8);
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            if (MiniJson.Deserialize(text) is Dictionary<string, object> dict)
                                return dict;
                        }
                    }
                }
                catch (IOException)
                {
                    // The launcher may still be atomically replacing the file.
                }
                if (watch.ElapsedMilliseconds >= MaxManifestWaitMilliseconds) return null;
                Thread.Sleep(100);
            }
        }

        private static bool ValidateManifest(
            Dictionary<string, object> manifest,
            string manifestPath,
            out string nonce,
            out string claim,
            out string error)
        {
            nonce = "";
            claim = "";
            error = "";

            if (GetLong(manifest, "schemaVersion", 0) != ManifestSchemaVersion)
            {
                error = "unsupported manifest schemaVersion";
                return false;
            }
            if (!string.Equals(GetString(manifest, "role"), RoleName, StringComparison.Ordinal))
            {
                error = "manifest role mismatch";
                return false;
            }

            long generation = GetLong(manifest, "generation", 0);
            if (generation < 1 || generation > int.MaxValue)
            {
                error = "invalid generation";
                return false;
            }

            nonce = GetString(manifest, "nonce");
            if (!IsValidNonce(nonce))
            {
                error = "invalid nonce";
                nonce = "";
                return false;
            }

            Process process = Process.GetCurrentProcess();
            if (GetLong(manifest, "pid", 0) != process.Id)
            {
                error = "PID mismatch";
                return false;
            }

            string actualStart = ProcessStartTimeUtcOfCurrentProcess();
            string manifestStart = GetString(manifest, "processStartTimeUtc");
            if (!TryParseUtc(actualStart, out DateTime actualStartUtc)
                || !TryParseUtc(manifestStart, out DateTime manifestStartUtc)
                || Math.Abs((actualStartUtc - manifestStartUtc).TotalSeconds) > ProcessStartToleranceSeconds)
            {
                error = "process start time mismatch";
                return false;
            }

            string projectPath = CanonicalPath(GetProjectPath());
            string manifestProject = CanonicalPath(GetString(manifest, "projectPath"));
            if (string.IsNullOrEmpty(manifestProject)
                || !string.Equals(projectPath, manifestProject, PathComparison))
            {
                error = "project path mismatch";
                return false;
            }

            string manifestUnityVersion = GetString(manifest, "unityVersion");
            if (!string.Equals(manifestUnityVersion, Application.unityVersion, StringComparison.Ordinal))
            {
                error = "Unity version mismatch";
                return false;
            }

            string unityExecutable = CanonicalPath(GetString(manifest, "unityExecutable"));
            string actualExecutable = CanonicalPath(EditorApplication.applicationPath);
            if (!File.Exists(unityExecutable)
                || !string.Equals(unityExecutable, actualExecutable, PathComparison))
            {
                error = "Unity executable mismatch";
                return false;
            }

            string mode = GetString(manifest, "mode");
            bool noGraphics = HasArgument("-nographics");
            if (string.Equals(mode, "batch-gpu", StringComparison.Ordinal))
            {
                if (noGraphics) { error = "batch-gpu manifest cannot run with -nographics"; return false; }
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    error = "batch-gpu requested but no graphics device is available";
                    return false;
                }
            }
            else if (string.Equals(mode, "batch-cpu", StringComparison.Ordinal))
            {
                if (!noGraphics) { error = "batch-cpu manifest requires -nographics"; return false; }
            }
            else
            {
                error = "unsupported worker mode";
                return false;
            }

            string claimSource = nonce + "|" + manifestPath + "|" + process.Id + "|"
                + process.StartTime.ToUniversalTime().Ticks + "|" + generation;
            claim = Sha256Hex(claimSource);
            return true;
        }

        private static bool ValidateLaunchWindow(Dictionary<string, object> manifest, out string error)
        {
            error = "";
            if (!TryParseUtc(GetString(manifest, "createdAtUtc"), out DateTime created)
                || !TryParseUtc(GetString(manifest, "expiresAtUtc"), out DateTime expires))
            {
                error = "missing/invalid createdAtUtc or expiresAtUtc";
                return false;
            }
            DateTime now = DateTime.UtcNow;
            if (expires <= created)
            {
                error = "expiresAtUtc must be after createdAtUtc";
                return false;
            }
            if (now < created.AddSeconds(-5.0))
            {
                error = "manifest is not valid yet";
                return false;
            }
            if (now > expires)
            {
                error = "manifest launch window expired";
                return false;
            }
            return true;
        }

        public static bool IsAuthorized(HttpListenerRequest request)
        {
            if (!IsManagedWorker) return true;
            string supplied = request != null ? request.Headers[TokenHeader] : null;
            return FixedTimeEquals(supplied, _nonce);
        }

        /// <summary>
        /// Safe native shutdown request used by the supervisor. It refuses while
        /// compiling/updating/playing, refuses unnamed dirty scenes, saves or
        /// discards named dirty scenes only when explicitly requested, and exits
        /// via EditorApplication.Exit after a short delay so the ticket response
        /// can flush. Requires an authenticated managed worker.
        /// </summary>
        public static object RequestSafeExit(Dictionary<string, object> args)
        {
            if (!IsManagedWorker)
                return new { success = false, code = "mode_required", error = "mano/worker-exit is only available on a managed worker." };
            if (_safeExitScheduled)
                return new { success = true, exitScheduled = true, alreadyScheduled = true, savedScenes = _safeExitSavedScenes };
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return new { success = false, code = "compiling", error = "Refusing exit while Unity is compiling or updating assets." };
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isPlaying)
                return new { success = false, code = "playing", error = "Refusing exit while Play Mode is active or changing." };

            bool saveNamed = GetBool(args, "saveNamedScenes", false);
            bool discard = GetBool(args, "discardUnsaved", false);
            var named = new List<Scene>();
            var unnamed = new List<Scene>();
            foreach (Scene scene in SceneManager.GetAllScenes())
            {
                if (!scene.isDirty) continue;
                if (string.IsNullOrEmpty(scene.path)) unnamed.Add(scene);
                else named.Add(scene);
            }
            if (unnamed.Count > 0)
            {
                return new
                {
                    success = false,
                    code = "unnamed_dirty_scene",
                    error = "Refusing exit because an unsaved scene has no asset path. Save it with an explicit path before stopping the worker.",
                    unnamedScenes = unnamed.Count,
                };
            }
            if (named.Count > 0 && !saveNamed && !discard)
            {
                var names = new List<string>();
                foreach (Scene scene in named) names.Add(scene.path);
                return new
                {
                    success = false,
                    code = "dirty_scenes",
                    error = "Refusing exit with dirty saved scenes. Retry with saveNamedScenes=true or discardUnsaved=true explicitly.",
                    dirtyScenes = names,
                };
            }
            var saved = new List<string>();
            var discarded = new List<string>();
            if (saveNamed)
            {
                foreach (Scene scene in named)
                {
                    if (!EditorSceneManager.SaveScene(scene, scene.path))
                    {
                        return new
                        {
                            success = false,
                            code = "save_failed",
                            error = "Failed to save scene: " + scene.path,
                            savedScenes = saved,
                        };
                    }
                    saved.Add(scene.path);
                }
                AssetDatabase.SaveAssets();
            }
            else if (discard)
            {
                foreach (Scene scene in named) discarded.Add(scene.path);
            }

            _safeExitSavedScenes = string.Join(",", saved);
            _safeExitScheduled = true;
            _safeExitAt = EditorApplication.timeSinceStartup + 0.5;
            EditorApplication.update -= SafeExitTick;
            EditorApplication.update += SafeExitTick;
            return new
            {
                success = true,
                exitScheduled = true,
                savedScenes = saved,
                discardedScenes = discarded,
            };
        }

        private static void SafeExitTick()
        {
            if (!_safeExitScheduled) return;
            if (EditorApplication.timeSinceStartup < _safeExitAt) return;
            _safeExitScheduled = false;
            EditorApplication.update -= SafeExitTick;
            EditorApplication.Exit(0);
        }

        private static bool GetBool(Dictionary<string, object> args, string key, bool fallback)
        {
            if (args == null || !args.TryGetValue(key, out object value) || value == null) return fallback;
            if (value is bool b) return b;
            bool parsed;
            return bool.TryParse(value.ToString(), out parsed) ? parsed : fallback;
        }

        public static Dictionary<string, object> GetRegistryMetadata()
        {
            if (!IsManagedWorker) return null;
            return new Dictionary<string, object>
            {
                { "managed", true },
                { "workerGeneration", Generation },
                { "workerMode", Mode },
                { "workerId", _workerId },
                { "processStartTimeUtc", ProcessStartTimeUtc },
            };
        }

        public static object GetWorkerInfo()
        {
            if (!IsManagedWorker)
            {
                return new Dictionary<string, object>
                {
                    { "role", "interactive-or-batch" },
                    { "managed", false },
                };
            }
            return new Dictionary<string, object>
            {
                { "role", RoleName },
                { "managed", true },
                { "generation", Generation },
                { "workerId", _workerId },
                { "mode", Mode },
                { "projectPath", ProjectPath },
                { "processId", Process.GetCurrentProcess().Id },
                { "processStartTimeUtc", ProcessStartTimeUtc },
                { "unityVersion", Application.unityVersion },
                { "unityExecutable", UnityExecutable },
                { "protocolVersion", MCPRequestQueue.ProtocolVersion },
                { "queueSessionId", MCPRequestQueue.SessionId },
            };
        }

        public static bool IsValidNonce(string nonce)
        {
            if (string.IsNullOrEmpty(nonce)) return false;
            if (nonce.Length < MinNonceLength || nonce.Length > MaxNonceLength) return false;
            for (int i = 0; i < nonce.Length; i++)
            {
                char c = nonce[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return false;
            }
            return true;
        }

        private static bool FixedTimeEquals(string supplied, string expected)
        {
            if (string.IsNullOrEmpty(supplied) || string.IsNullOrEmpty(expected)) return false;
            byte[] a = Encoding.UTF8.GetBytes(supplied);
            byte[] b = Encoding.UTF8.GetBytes(expected);
            int length = Math.Min(a.Length, b.Length);
            int diff = a.Length ^ b.Length;
            for (int i = 0; i < length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static string GetProjectPath()
        {
            string dataPath = Application.dataPath;
            if (dataPath.EndsWith("/Assets", StringComparison.OrdinalIgnoreCase))
                return dataPath.Substring(0, dataPath.Length - "/Assets".Length);
            if (dataPath.EndsWith("\\Assets", StringComparison.OrdinalIgnoreCase))
                return dataPath.Substring(0, dataPath.Length - "\\Assets".Length);
            return Directory.GetParent(dataPath).FullName;
        }

        private static string CanonicalPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            try { return Path.GetFullPath(path).TrimEnd('\\', '/'); }
            catch { return ""; }
        }

        private static StringComparison PathComparison =>
            Application.platform == RuntimePlatform.WindowsEditor
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

        private static string ProcessStartTimeUtcOfCurrentProcess()
        {
            try { return Process.GetCurrentProcess().StartTime.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture); }
            catch { return DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture); }
        }

        private static bool TryParseUtc(string value, out DateTime utc)
        {
            // RoundtripKind is intentionally exclusive of AssumeUniversal/AdjustToUniversal.
            // Manifests are emitted as UTC ISO-8601 (Z), so RoundtripKind preserves Kind.
            if (DateTime.TryParse(value, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out DateTime parsed))
            {
                utc = parsed.Kind == DateTimeKind.Utc ? parsed : parsed.ToUniversalTime();
                return true;
            }
            utc = default(DateTime);
            return false;
        }

        private static string FindArgument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return null;
        }

        private static bool HasArgument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            return dict.TryGetValue(key, out object value) && value != null ? value.ToString() : "";
        }

        private static long GetLong(Dictionary<string, object> dict, string key, long fallback)
        {
            if (!dict.TryGetValue(key, out object value) || value == null) return fallback;
            try { return Convert.ToInt64(value, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        private static string Sha256Hex(string text)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                var builder = new StringBuilder(bytes.Length * 2);
                for (int i = 0; i < bytes.Length; i++) builder.Append(bytes[i].ToString("x2"));
                return builder.ToString();
            }
        }
    }
}
