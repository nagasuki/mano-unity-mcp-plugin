using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace UnityMCP.Editor
{
    /// <summary>
    /// Native Mano-only preview routes. These capture an isolated prefab copy or
    /// an additively loaded scene through a real Unity camera/RenderTexture so
    /// source assets and the currently open scenes are not saved or rewritten.
    /// </summary>
    public static class MCPPreviewCommands
    {
        public static object CaptureUi(Dictionary<string, object> args)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || !SystemInfo.supportsRenderTextures)
            {
                return new
                {
                    success = false,
                    error = "Native UI capture requires a graphics device; this managed worker is running without one (batch-cpu/-nographics).",
                    code = "gpu_required",
                    requiredMode = "batch-gpu",
                    safeAlternative = "Switch the project worker to batch-gpu (mano_worker action switch with mode batch-gpu), then retry the preview."
                };
            }

            string prefabPath = args.TryGetValue("prefab", out var prefabValue) ? prefabValue?.ToString() ?? "" : "";
            string scenePath = args.TryGetValue("scene", out var sceneValue) ? sceneValue?.ToString() ?? "" : "";
            bool usePrefab = !string.IsNullOrEmpty(prefabPath);
            bool useScene = !string.IsNullOrEmpty(scenePath);
            if (usePrefab == useScene)
            {
                return new
                {
                    success = false,
                    error = "UI preview requires exactly one of 'prefab' (uGUI prefab asset path) or 'scene' (scene asset path).",
                    code = "invalid_input"
                };
            }

            int width;
            int height;
            if (!TryReadDimension(args, "width", out width) || !TryReadDimension(args, "height", out height)
                || width <= 0 || height <= 0 || width > 8192 || height > 8192
                || (long)width * height > 33554432)
            {
                return new
                {
                    success = false,
                    error = "width and height must be positive integers up to 8192 each, with at most 33554432 pixels.",
                    code = "invalid_capture_dimensions"
                };
            }

            GameObject prefab = null;
            if (usePrefab)
            {
                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null)
                {
                    return new
                    {
                        success = false,
                        error = $"No prefab asset found at '{prefabPath}'.",
                        code = "asset_not_found"
                    };
                }
            }
            else
            {
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
                {
                    return new
                    {
                        success = false,
                        error = $"No scene asset found at '{scenePath}'.",
                        code = "asset_not_found"
                    };
                }
                if (IsSceneCurrentlyLoaded(scenePath))
                {
                    return new
                    {
                        success = false,
                        error = $"Scene '{scenePath}' is already open. UI scene preview opens an isolated additive copy, so close the open scene first or preview a uGUI prefab instead.",
                        code = "scene_already_open",
                        safeAlternative = "Close the open scene (or switch to another scene) before previewing it by path, or preview a prefab with mano_preview_ui."
                    };
                }
            }

            Scene previewScene = default;
            Scene previousActiveScene = SceneManager.GetActiveScene();
            GameObject instance = null;
            GameObject previewCameraObject = null;
            GameObject wrapperCanvasObject = null;
            RenderTexture renderTexture = null;
            Texture2D texture = null;
            RenderTexture previousActive = RenderTexture.active;
            try
            {
                Canvas[] canvases;
                GameObject[] tmpRoots;
                string sourceKind;
                string sourcePath;

                if (usePrefab)
                {
                    // Use a normal additive scene made temporarily active instead
                    // of an Editor preview scene: Camera.Render must see the Canvas
                    // and uGUI's CanvasUpdateRegistry for the objects being captured.
                    previewScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                    if (previewScene.IsValid() && previewScene.isLoaded)
                    {
                        SceneManager.SetActiveScene(previewScene);
                    }
                    instance = PrefabUtility.InstantiatePrefab(prefab, previewScene) as GameObject;
                    if (instance == null)
                    {
                        return new
                        {
                            success = false,
                            error = $"Unable to instantiate UI prefab '{prefabPath}'.",
                            code = "prefab_instantiate_failed"
                        };
                    }
                    instance.SetActive(true);
                    canvases = instance.GetComponentsInChildren<Canvas>(true);
                    if (canvases.Length == 0)
                    {
                        // A UI prefab can be a panel/control without a root Canvas.
                        // Wrap it in a preview-only Canvas in the isolated scene.
                        if (instance.GetComponentInChildren<Graphic>(true) == null)
                        {
                            return new
                            {
                                success = false,
                                error = $"Prefab '{prefabPath}' contains no uGUI Canvas/Graphic to preview.",
                                code = "no_ui_content"
                            };
                        }
                        wrapperCanvasObject = new GameObject("__ManoPreviewCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
                        SceneManager.MoveGameObjectToScene(wrapperCanvasObject, previewScene);
                        instance.transform.SetParent(wrapperCanvasObject.transform, false);
                        canvases = new[] { wrapperCanvasObject.GetComponent<Canvas>() };
                    }
                    tmpRoots = new[] { instance };
                    sourceKind = "prefab";
                    sourcePath = prefabPath;
                }
                else
                {
                    previewScene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                    if (!previewScene.IsValid() || !previewScene.isLoaded)
                    {
                        return new
                        {
                            success = false,
                            error = $"Unable to open scene '{scenePath}' in an isolated additive scene.",
                            code = "scene_open_failed"
                        };
                    }
                    SceneManager.SetActiveScene(previewScene);
                    var roots = previewScene.GetRootGameObjects();
                    canvases = roots
                        .SelectMany(root => root.GetComponentsInChildren<Canvas>(true))
                        .ToArray();
                    if (canvases.Length == 0)
                    {
                        return new
                        {
                            success = false,
                            error = $"Scene '{scenePath}' contains no uGUI Canvas to preview.",
                            code = "no_ui_content"
                        };
                    }
                    tmpRoots = roots;
                    sourceKind = "scene";
                    sourcePath = scenePath;
                }

                previewCameraObject = new GameObject("__ManoPreviewCamera", typeof(Camera));
                SceneManager.MoveGameObjectToScene(previewCameraObject, previewScene);
                var previewCamera = previewCameraObject.GetComponent<Camera>();
                previewCamera.clearFlags = CameraClearFlags.SolidColor;
                previewCamera.backgroundColor = new Color(0f, 0f, 0f, 1f);
                previewCamera.orthographic = true;
                previewCamera.orthographicSize = 5f;
                previewCamera.nearClipPlane = 0.1f;
                previewCamera.farClipPlane = 1000f;
                previewCamera.allowHDR = false;
                previewCamera.allowMSAA = false;
                previewCamera.cullingMask = ~0;

                int convertedOverlayCanvases = 0;
                int activeCanvasCount = 0;
                foreach (var canvas in canvases)
                {
                    if (canvas == null || !canvas.gameObject.activeInHierarchy) continue;
                    activeCanvasCount++;
                    // ScreenSpaceOverlay cannot be captured through a camera, so
                    // convert only this temporary scene copy to ScreenSpaceCamera.
                    if (canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                    {
                        canvas.renderMode = RenderMode.ScreenSpaceCamera;
                        canvas.planeDistance = 1f;
                        canvas.worldCamera = previewCamera;
                        convertedOverlayCanvases++;
                    }
                    else if (canvas.renderMode == RenderMode.ScreenSpaceCamera)
                    {
                        canvas.worldCamera = previewCamera;
                        if (canvas.planeDistance <= 0f) canvas.planeDistance = 1f;
                    }
                }

                renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                {
                    antiAliasing = 1,
                    useMipMap = false,
                    autoGenerateMips = false
                };
                renderTexture.Create();
                previewCamera.targetTexture = renderTexture;

                Canvas.ForceUpdateCanvases();
                ForceTmpMeshRebuild(tmpRoots);
                foreach (var canvas in canvases)
                {
                    if (canvas == null || !canvas.isActiveAndEnabled) continue;
                    var root = canvas.transform as RectTransform;
                    if (root != null) LayoutRebuilder.ForceRebuildLayoutImmediate(root);
                }
                Canvas.ForceUpdateCanvases();

                RenderTexture.active = renderTexture;
                previewCamera.Render();
                texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                texture.Apply(false, false);
                byte[] png = texture.EncodeToPNG();
                if (png == null || png.Length == 0)
                {
                    return new
                    {
                        success = false,
                        error = "UI preview encoded no PNG data.",
                        code = "preview_encode_failed"
                    };
                }

                var result = new Dictionary<string, object>
                {
                    { "success", true },
                    { "base64", Convert.ToBase64String(png) },
                    { "width", width },
                    { "height", height },
                    { "sourceKind", sourceKind },
                    { sourceKind, sourcePath },
                    { "canvasCount", activeCanvasCount },
                    { "convertedOverlayCanvases", convertedOverlayCanvases },
                    { "approximate", convertedOverlayCanvases > 0 },
                    { "approximationReason", convertedOverlayCanvases > 0
                        ? "ScreenSpaceOverlay canvases were converted to ScreenSpaceCamera on the isolated copy for camera capture; this is not a composed Game View overlay capture."
                        : "" },
                    { "source", "native uGUI isolated additive scene / ScreenSpaceCamera RenderTexture" }
                };
                return result;
            }
            catch (Exception error)
            {
                return new
                {
                    success = false,
                    error = $"UI preview failed: {error.GetBaseException().Message}",
                    code = "ui_preview_failed"
                };
            }
            finally
            {
                RenderTexture.active = previousActive;
                if (previewCameraObject != null)
                {
                    var camera = previewCameraObject.GetComponent<Camera>();
                    if (camera != null) camera.targetTexture = null;
                }
                // Destroy every temporary object explicitly so preview
                // materials/fonts/textures can be released before closing.
                if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
                if (renderTexture != null)
                {
                    renderTexture.Release();
                    UnityEngine.Object.DestroyImmediate(renderTexture);
                }
                if (previewCameraObject != null) UnityEngine.Object.DestroyImmediate(previewCameraObject);
                if (instance != null) UnityEngine.Object.DestroyImmediate(instance);
                if (wrapperCanvasObject != null) UnityEngine.Object.DestroyImmediate(wrapperCanvasObject);
                if (previewScene.IsValid() && previewScene.isLoaded)
                {
                    if (previousActiveScene.IsValid() && previousActiveScene.isLoaded)
                    {
                        SceneManager.SetActiveScene(previousActiveScene);
                    }
                    EditorSceneManager.CloseScene(previewScene, true);
                }
            }
        }

        private static bool IsSceneCurrentlyLoaded(string scenePath)
        {
            string normalized = scenePath.Replace('\\', '/');
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                var scene = SceneManager.GetSceneAt(index);
                if (scene.IsValid() && string.Equals(scene.path.Replace('\\', '/'), normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool TryReadDimension(Dictionary<string, object> args, string key, out int value)
        {
            value = 0;
            if (!args.TryGetValue(key, out var raw) || raw == null) return false;
            try
            {
                value = Convert.ToInt32(raw, System.Globalization.CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void ForceTmpMeshRebuild(GameObject[] roots)
        {
            foreach (var root in roots)
            {
                if (root == null) continue;
                foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (behaviour == null) continue;
                    var type = behaviour.GetType();
                    if (type.FullName == null || !type.FullName.StartsWith("TMPro.", StringComparison.Ordinal)) continue;
                    try
                    {
                        var method = type.GetMethod("ForceMeshUpdate", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
                        if (method != null)
                        {
                            method.Invoke(behaviour, null);
                            continue;
                        }
                        method = type.GetMethod("ForceMeshUpdate", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(bool) }, null);
                        if (method != null) method.Invoke(behaviour, new object[] { true });
                    }
                    catch
                    {
                        // TMP is optional; do not fail UI preview because a text
                        // component could not be rebuilt before rendering.
                    }
                }
            }
        }
    }
}
