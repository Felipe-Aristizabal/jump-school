using Unity.Cinemachine;
using UnityEngine;

namespace RLPlatform.View
{
    /// <summary>
    /// Keeps an orthographic Cinemachine camera's view inside the level rectangle.
    /// A math clamp instead of CinemachineConfiner2D: a confiner needs a Collider2D, and the agents' ray sensors would see it.
    /// </summary>
    [AddComponentMenu("")] // added by CameraDirector
    public class ClampToLevel : CinemachineExtension
    {
        public Rect Bounds;

        protected override void PostPipelineStageCallback(CinemachineVirtualCameraBase vcam, CinemachineCore.Stage stage, ref CameraState state, float deltaTime)
        {
            if (stage != CinemachineCore.Stage.Body) return;
            float halfH = state.Lens.OrthographicSize, halfW = halfH * state.Lens.Aspect;
            var p = state.RawPosition;
            p.x = Bounds.width <= 2 * halfW ? Bounds.center.x : Mathf.Clamp(p.x, Bounds.xMin + halfW, Bounds.xMax - halfW);
            p.y = Bounds.height <= 2 * halfH ? Bounds.center.y : Mathf.Clamp(p.y, Bounds.yMin + halfH, Bounds.yMax - halfH);
            state.RawPosition = p;
        }
    }
}
