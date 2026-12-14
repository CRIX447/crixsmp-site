// CRIX OPTIMIZER - unofficial Gorilla Tag performance mod. Copyright (C) 2026 CRIX OPTIMIZER contributors.
// Licensed under the GNU General Public License v3.0 or later; see LICENSE.

using System;
using System.Collections.Generic;
using CRIXOptimizer.Utilities;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace CRIXOptimizer.GPU
{
    /// <summary>
    /// Keeps the desktop view sharp while the VR eye resolution is lowered. URP reads one render scale (the active URP
    /// asset's) for every camera, so CRIX's eye-resolution cap (0.51 for one user) also drew the window camera that OBS
    /// records at half resolution: a pixelated video. Around the render of each camera that draws the desktop view
    /// (a Game camera that does not render to the headset and draws to the window or into CRIX's spectator texture),
    /// this sets the asset's render scale to 1.0 and puts the lowered value back as soon as that camera is done (and
    /// again at the start of the next frame, should a render have been cut short), so the headset keeps the cap. URP
    /// reads the scale when it sets a camera up, after beginCameraRendering. Setting a camera up also writes that scale to
    /// every XR display (XRSystem.SetRenderScale -> scaleOfAllRenderTargets, URP 17), and the headset camera's eye
    /// textures are sized from the display's value BEFORE it sets itself up (XRSystem.NewLayout comes first): so the
    /// displays get the lowered value back as well, or the next frame's eyes would render at full size. Cameras of mods that render into their own
    /// textures (minimaps, tablets) are left alone. The window camera then draws 4x the pixels it did at 0.5: about 2
    /// megapixels at 1080p, a small part of one eye.
    /// </summary>
    internal sealed class DesktopViewResolution : IDisposable
    {
        private readonly Action<ScriptableRenderContext, Camera> begin;
        private readonly Action<ScriptableRenderContext, Camera> end;
        private readonly Action<ScriptableRenderContext, List<Camera>> beginFrame;
        private object asset;
        private Func<float> get;
        private Action<float> set;
        private float saved = -1f;
        private bool installed;
        private readonly List<XRDisplaySubsystem> displays = new List<XRDisplaySubsystem>();

        public DesktopViewResolution()
        {
            begin = OnBeginCamera;
            end = OnEndCamera;
            beginFrame = (c, l) => Restore();
        }

        /// <summary>Renders of the desktop view at full resolution so far (for the report).</summary>
        public long Raised { get; private set; }

        public void Install()
        {
            if (installed)
                return;
            RenderPipelineManager.beginCameraRendering += begin;
            RenderPipelineManager.endCameraRendering += end;
            RenderPipelineManager.beginContextRendering += beginFrame;
            installed = true;
        }

        public void Dispose()
        {
            if (!installed)
                return;
            installed = false;
            RenderPipelineManager.beginCameraRendering -= begin;
            RenderPipelineManager.endCameraRendering -= end;
            RenderPipelineManager.beginContextRendering -= beginFrame;
            Restore();
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera cam)
        {
            try
            {
                if (saved >= 0f || !IsDesktopView(cam) || !Bind())
                    return;
                float scale = get();
                if (scale >= 0.95f)
                    return;
                saved = scale;
                set(1f);
                Raised++;
            }
            catch
            {
                saved = -1f;
            }
        }

        private void OnEndCamera(ScriptableRenderContext context, Camera cam) => Restore();

        private void Restore()
        {
            if (saved < 0f)
                return;
            try
            {
                set?.Invoke(saved);
            }
            catch
            {
                // the asset is gone
            }
            try
            {
                // Undo what URP wrote to the headset displays while setting the desktop camera up.
                SubsystemManager.GetSubsystems(displays);
                foreach (XRDisplaySubsystem d in displays)
                    d.scaleOfAllRenderTargets = saved;
            }
            catch
            {
                // no XR display
            }
            saved = -1f;
        }

        /// <summary>Binds to the active URP asset (which a mod may have switched).</summary>
        private bool Bind()
        {
            object current = GraphicsSettings.currentRenderPipeline;
            if (current == null)
                return false;
            if (!ReferenceEquals(current, asset))
            {
                asset = current;
                get = Accessors.BoundGetter<float>(current, "renderScale");
                set = Accessors.BoundSetter<float>(current, "renderScale");
            }
            return get != null && set != null;
        }

        private static bool IsDesktopView(Camera cam)
        {
            if (cam == null || cam.cameraType != CameraType.Game || CameraRoles.RendersToHeadset(cam))
                return false;
            RenderTexture target = cam.targetTexture;
            return target == null || SpectatorCameraModule.IsSpectatorTexture(target);
        }
    }
}
