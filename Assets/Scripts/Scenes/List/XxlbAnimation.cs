using UnityEngine;

#nullable enable
namespace MajdataPlay.Scenes.List
{
    /// <summary>Animates the Pulse Beacon shown in the song list and result scenes.</summary>
    public sealed class XxlbAnimation : MonoBehaviour
    {
        /// <summary>The beacon for the active scene.</summary>
        public static XxlbAnimation? instance;

        /// <summary>The scale assigned by the scene when the beacon is at rest.</summary>
        private Vector3 _restScale;

        /// <summary>The time remaining in the current pulse.</summary>
        private float _remaining;

        /// <summary>The largest scale increase of the current pulse.</summary>
        private float _strength;

        /// <summary>The length in seconds of a single pulse.</summary>
        private const float Duration = 0.34f;

        private void Awake()
        {
            instance = this;
            _restScale = transform.localScale;
        }

        private void LateUpdate()
        {
            if (_remaining <= 0f)
            {
                return;
            }
            _remaining = Mathf.Max(0f, _remaining - Time.unscaledDeltaTime);
            transform.localScale = _restScale * (1f + _strength * Mathf.Sin(Mathf.PI * _remaining / Duration));
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }
        }

        /// <summary>Starts the selection feedback pulse.</summary>
        public void PlayTouchAnimation()
        {
            Pulse(0.12f);
        }

        /// <summary>Starts the success feedback pulse.</summary>
        public void PlayGoodAnimation()
        {
            Pulse(0.20f);
        }

        /// <summary>Starts the result feedback pulse.</summary>
        public void PlayBadAnimation()
        {
            Pulse(0.07f);
        }

        /// <summary>Restarts the pulse at the requested strength.</summary>
        /// <param name="strength">The scale increase at the peak of the pulse.</param>
        private void Pulse(float strength)
        {
            _strength = strength;
            _remaining = Duration;
        }
    }
}
