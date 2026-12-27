using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NeonDistrict.Tests.PlayMode
{
    public static class V22RuntimeCapture
    {
        public static byte[] CapturePng(Camera camera, int width, int height)
            => Render(camera, width, height, true);

        // Reference pass keeps overlay canvases on the display, outside the camera target.
        internal static byte[] CaptureCameraOnly(Camera camera, int width, int height)
            => Render(camera, width, height, false);

        private static byte[] Render(Camera camera, int width, int height, bool includeOverlay)
        {
            if (!camera) throw new ArgumentNullException(nameof(camera));
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new InvalidOperationException("Graphics device required");

            var active = RenderTexture.active;
            var previous = camera.targetTexture;
            var canvases = new List<(Canvas canvas, Camera original, float distance)>();
            var srgbWrite = GL.sRGBWrite;
            var hdr = camera.allowHDR && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf);
            var target = RenderTexture.GetTemporary(width, height, 24,
                hdr ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32,
                hdr ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
            RenderTexture display = null;
            Texture2D pixels = null;
            try
            {
                camera.targetTexture = target;
                if (includeOverlay)
                    AttachOverlays(camera, canvases);
                Canvas.ForceUpdateCanvases();
                camera.Render();
                // Resolve the production HDR camera to display colour before 8-bit readback.
                if (hdr)
                {
                    display = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32,
                        RenderTextureReadWrite.sRGB);
                    GL.sRGBWrite = display.sRGB;
                    Graphics.Blit(target, display);
                }
                RenderTexture.active = hdr ? display : target;
                pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                pixels.Apply(false);
                return pixels.EncodeToPNG();
            }
            finally
            {
                if (camera) camera.targetTexture = previous;
                RenderTexture.active = active;
                GL.sRGBWrite = srgbWrite;
                if (display) RenderTexture.ReleaseTemporary(display);
                foreach (var saved in canvases)
                {
                    if (!saved.canvas) continue;
                    saved.canvas.planeDistance = saved.distance;
                    saved.canvas.worldCamera = saved.original;
                    saved.canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                }
                RenderTexture.ReleaseTemporary(target);
                if (pixels) UnityEngine.Object.Destroy(pixels);
                Canvas.ForceUpdateCanvases();
            }
        }

        private static void AttachOverlays(Camera camera, List<(Canvas, Camera, float)> canvases)
        {
            foreach (var canvas in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            {
                if (!canvas.isActiveAndEnabled || !canvas.isRootCanvas ||
                    canvas.renderMode != RenderMode.ScreenSpaceOverlay ||
                    canvas.targetDisplay != camera.targetDisplay) continue;
                canvases.Add((canvas, canvas.worldCamera, canvas.planeDistance));
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = camera.nearClipPlane + .01f;
            }
        }
    }
}
