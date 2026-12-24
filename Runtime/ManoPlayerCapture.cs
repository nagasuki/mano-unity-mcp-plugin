using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace Mano.UnityMcp
{
    /// <summary>
    /// Optional player-build helper for the Mano CLI/player capture path.
    /// It is dormant unless the player is launched with -manoCapturePath.
    /// </summary>
    public static class ManoPlayerCaptureBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            string capturePath = null;
            string triggerPath = null;
            string readyPath = null;
            int waitFrames = 2;
            for (int i = 0; i < arguments.Length; i++)
            {
                if (arguments[i] == "-manoCapturePath" && i + 1 < arguments.Length)
                {
                    capturePath = arguments[i + 1];
                }
                else if (arguments[i] == "-manoCaptureFrames" && i + 1 < arguments.Length)
                {
                    int parsed;
                    if (int.TryParse(arguments[i + 1], out parsed) && parsed >= 0 && parsed <= 600)
                    {
                        waitFrames = parsed;
                    }
                }
                else if (arguments[i] == "-manoCaptureTrigger" && i + 1 < arguments.Length)
                {
                    triggerPath = arguments[i + 1];
                }
                else if (arguments[i] == "-manoCaptureReady" && i + 1 < arguments.Length)
                {
                    readyPath = arguments[i + 1];
                }
            }

            if (string.IsNullOrEmpty(capturePath))
            {
                return;
            }

            GameObject host = new GameObject("Mano Player Capture");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<ManoPlayerCaptureRunner>().Configure(capturePath, waitFrames, triggerPath, readyPath);
        }
    }

    public sealed class ManoPlayerCaptureRunner : MonoBehaviour
    {
        private string _capturePath;
        private string _triggerPath;
        private string _readyPath;
        private int _waitFrames;

        public void Configure(string capturePath, int waitFrames, string triggerPath = null, string readyPath = null)
        {
            _capturePath = capturePath;
            _waitFrames = Mathf.Clamp(waitFrames, 0, 600);
            _triggerPath = string.IsNullOrEmpty(triggerPath) ? null : triggerPath;
            _readyPath = string.IsNullOrEmpty(readyPath) ? null : readyPath;
        }

        private IEnumerator Start()
        {
            for (int i = 0; i < _waitFrames; i++)
            {
                yield return null;
            }

            // Interactive standalone-player capture: signal that the game loop
            // and helper are ready, then wait for the host (which focuses this
            // window, sends real OS keyboard input and writes the trigger).
            if (!string.IsNullOrEmpty(_triggerPath))
            {
                if (!string.IsNullOrEmpty(_readyPath))
                {
                    try
                    {
                        string readyDirectory = Path.GetDirectoryName(_readyPath);
                        if (!string.IsNullOrEmpty(readyDirectory))
                        {
                            Directory.CreateDirectory(readyDirectory);
                        }
                        File.WriteAllText(_readyPath, "ready\n");
                    }
                    catch (Exception error)
                    {
                        Debug.LogError("[mano-runtime-capture] could not write ready signal path=" + _readyPath + " error=" + error.Message);
                        Application.Quit(4);
                        yield break;
                    }
                    Debug.Log("[mano-runtime-capture] ready signal written path=" + _readyPath);
                }
                float deadline = Time.realtimeSinceStartup + 60f;
                while (!File.Exists(_triggerPath) && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                if (!File.Exists(_triggerPath))
                {
                    Debug.LogError("[mano-runtime-capture] capture trigger was not written within 60 seconds path=" + _triggerPath);
                    Application.Quit(3);
                    yield break;
                }
                Debug.Log("[mano-runtime-capture] trigger observed path=" + _triggerPath);
                // Let input-driven game state settle for a couple of frames.
                yield return null;
                yield return null;
            }
            yield return new WaitForEndOfFrame();

            // Never mistake a stale file from a previous launch for this capture.
            try
            {
                if (File.Exists(_capturePath))
                {
                    File.Delete(_capturePath);
                }
            }
            catch (Exception error)
            {
                Debug.LogWarning("[mano-runtime-capture] could not remove stale capture: " + error.Message);
            }

            bool wrote = false;
            try
            {
                string directory = Path.GetDirectoryName(_capturePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                Texture2D screenshot = ScreenCapture.CaptureScreenshotAsTexture();
                if (screenshot != null)
                {
                    File.WriteAllBytes(_capturePath, screenshot.EncodeToPNG());
                    UnityEngine.Object.Destroy(screenshot);
                    wrote = true;
                }
            }
            catch (Exception error)
            {
                Debug.LogWarning("[mano-runtime-capture] texture capture failed: " + error.Message);
            }

            bool fileCaptureRequested = false;
            if (!wrote)
            {
                try
                {
                    ScreenCapture.CaptureScreenshot(_capturePath, 1);
                    fileCaptureRequested = true;
                }
                catch (Exception error)
                {
                    Debug.LogWarning("[mano-runtime-capture] file capture failed: " + error.Message);
                }
            }

            if (!wrote && fileCaptureRequested)
            {
                float deadline = Time.realtimeSinceStartup + 8f;
                while (!File.Exists(_capturePath) && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                wrote = File.Exists(_capturePath);
            }

            if (wrote)
            {
                Debug.Log("[mano-runtime-capture] wrote frame path=" + _capturePath
                    + " resolution=" + Screen.width + "x" + Screen.height
                    + " batch=" + Application.isBatchMode
                    + " gfx=" + SystemInfo.graphicsDeviceType);
            }
            else
            {
                Debug.LogError("[mano-runtime-capture] failed to write frame path=" + _capturePath);
            }

            yield return new WaitForEndOfFrame();
            Application.Quit(wrote ? 0 : 1);
        }
    }
}
