using BusGame.Map;
using BusGame.Traffic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace BusGame.Core
{
    /// <summary>
    /// Applies Low / Medium / High quality presets targeting 30 FPS on mid-range Android devices
    /// and 60 FPS on high-end devices (render scale, shadows, MSAA, LOD bias, chunk radius, AI cap).
    /// </summary>
    public static class QualityPresetManager
    {
        public static void ApplyPreset(
            QualityPreset preset,
            MapChunkManager mapManager = null,
            TrafficManager trafficManager = null,
            PedestrianManager pedestrianManager = null)
        {
            GameSettings.Current.qualityPreset = preset;

            // Cap maximumDeltaTime so slow Android frames never cause a FixedUpdate spiral-of-death freeze
            Time.maximumDeltaTime = 0.08f;

            UniversalRenderPipelineAsset urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;

            switch (preset)
            {
                case QualityPreset.Low:
                    Application.targetFrameRate = 30;
                    QualitySettings.lodBias = 0.65f;
                    QualitySettings.shadowDistance = 35f;
                    if (urp != null)
                    {
                        urp.renderScale = 0.78f;
                        urp.msaaSampleCount = 1;
                        urp.shadowDistance = 35f;
                        urp.shadowCascadeCount = 1;
                        urp.maxAdditionalLightsCount = 4;
                    }
                    mapManager?.SetLoadRadius(1);
                    break;

                case QualityPreset.Medium:
                    Application.targetFrameRate = 30;
                    QualitySettings.lodBias = 1.0f;
                    QualitySettings.shadowDistance = 65f;
                    if (urp != null)
                    {
                        urp.renderScale = 0.90f;
                        urp.msaaSampleCount = 2;
                        urp.shadowDistance = 65f;
                        urp.shadowCascadeCount = 1;
                        urp.maxAdditionalLightsCount = 8;
                    }
                    mapManager?.SetLoadRadius(1);
                    break;

                case QualityPreset.High:
                    Application.targetFrameRate = 60;
                    QualitySettings.lodBias = 1.5f;
                    QualitySettings.shadowDistance = 130f;
                    if (urp != null)
                    {
                        urp.renderScale = 1.0f;
                        urp.msaaSampleCount = 4;
                        urp.shadowDistance = 130f;
                        urp.shadowCascadeCount = 4;
                        urp.maxAdditionalLightsCount = 8;
                    }
                    mapManager?.SetLoadRadius(2);
                    break;
            }

            trafficManager?.ApplyQualityPreset(preset);
            pedestrianManager?.ApplyQualityPreset(preset);
        }
    }
}
