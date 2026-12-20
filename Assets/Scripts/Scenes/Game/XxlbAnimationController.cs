using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Utils;
using System.Collections;
using System.Collections.Generic;
using Unity.IL2CPP.CompilerServices;
using UnityEngine;
using UnityEngine.UI;
#nullable enable
namespace MajdataPlay.Scenes.Game
{
    [Il2CppSetOption(Option.NullChecks, false)]
    [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
    public class XxlbAnimationController : MonoBehaviour
    {
        Image image;
        public Sprite[] sprites;

        short dir = 0;
        /// <summary>The scale of the indicator when it is at rest.</summary>
        private Vector3 _restScale;

        /// <summary>The remaining time of the hit pulse.</summary>
        private float _pulseRemaining;

        /// <summary>The length in seconds of one hit pulse.</summary>
        private const float PulseDuration = 0.23f;

        private void Awake()
        {
            Majdata<XxlbAnimationController>.Instance = this;
            image = GetComponent<Image>();
            _restScale = transform.localScale;
        }

        private void LateUpdate()
        {
            if (_pulseRemaining <= 0f)
            {
                return;
            }
            _pulseRemaining = Mathf.Max(0f, _pulseRemaining - Time.unscaledDeltaTime);
            transform.localScale = _restScale * (1f + 0.14f * Mathf.Sin(Mathf.PI * _pulseRemaining / PulseDuration));
        }

        public void Stepping()
        {
            _pulseRemaining = PulseDuration;
            image.sprite = sprites[1];
        }

        public void Dance(JudgeGrade result)
        {
            _pulseRemaining = PulseDuration;
            switch (result)
            {
                case JudgeGrade.Perfect:
                case JudgeGrade.FastPerfect2nd:
                case JudgeGrade.FastPerfect3rd:
                case JudgeGrade.LatePerfect2nd:
                case JudgeGrade.LatePerfect3rd:
                    if (dir == 0)//left
                    {
                        image.sprite = sprites[0];
                    }
                    if (dir == 1)//center
                    {
                        image.sprite = sprites[1];
                    }
                    if (dir == 2)//right
                    {
                        image.sprite = sprites[2];
                    }
                    if (dir == 3)//center
                    {
                        image.sprite = sprites[1];
                    }
                    dir++;
                    if (dir > 3) dir = 0;
                    break;
                default:
                    if (dir == 0)//left
                    {
                        image.sprite = sprites[3];
                    }
                    if (dir == 1)//center
                    {
                        image.sprite = sprites[1];
                    }
                    if (dir == 2)//right
                    {
                        image.sprite = sprites[4];
                    }
                    if (dir == 3)//center
                    {
                        image.sprite = sprites[1];
                    }
                    dir++;
                    if (dir > 3) dir = 0;
                    break;
            }
        }

        private void OnDestroy()
        {
            Majdata<XxlbAnimationController>.Free();
        }
    }
}
