using Unity.Cinemachine;
using UnityEngine;

namespace JumpSchool.View
{
    /// <summary>Shakes a Cinemachine camera for <see cref="ScreenShake"/> requests via an impulse.</summary>
    [RequireComponent(typeof(CinemachineImpulseListener))]
    public class ImpulseShaker : MonoBehaviour
    {
        private CinemachineImpulseSource _source;

        private void Awake()
        {
            _source = gameObject.AddComponent<CinemachineImpulseSource>();
            _source.DefaultVelocity = new Vector3(0.6f, 1f, 0);
        }

        private void OnEnable() => ScreenShake.Requested += Shake;
        private void OnDisable() => ScreenShake.Requested -= Shake;

        private void Shake(float amplitude, float duration)
        {
            _source.ImpulseDefinition.ImpulseDuration = duration;
            _source.GenerateImpulseWithForce(amplitude * 4f); // force 1 ≈ 0.25 units at the default velocity
        }
    }
}
