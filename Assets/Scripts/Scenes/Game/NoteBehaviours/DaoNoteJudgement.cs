using System;

#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Behaviours
{
    /// <summary>Grades cabinet input using the arcade window and hold release boundaries.</summary>
    internal static class DaoNoteJudgement
    {
        /// <summary>The width of one judgment frame in milliseconds.</summary>
        private const float FrameMs = 1000f / 60f;

        /// <summary>Checks whether the next slide area can be entered when the current area did not advance.</summary>
        /// <param name="areaCount">The total number of areas in the slide.</param>
        /// <param name="remaining">The number of areas that remain.</param>
        /// <param name="entered">Whether the current area was entered but its sensor remains held.</param>
        /// <param name="skipLength">The V slide's normalized turn length, or zero for other shapes.</param>
        /// <param name="isFan">Whether this queue is one lane of a fan slide.</param>
        /// <returns>Whether the next area may be considered.</returns>
        internal static bool CanSkipSlideArea(long areaCount, long remaining, bool entered, int skipLength, bool isFan = false)
        {
            if (remaining < 2)
            {
                return false;
            }
            if (isFan)
            {
                return true;
            }
            var index = areaCount - remaining;
            return skipLength switch
            {
                >= 1 and <= 3 => index != 1 || entered,
                4 => index is not (1 or 3) || entered,
                _ => areaCount > 3 || remaining != 2 || entered
            };
        }

        /// <summary>Grades a Tap or Hold head after applying the cabinet timing compensation.</summary>
        /// <param name="diffMs">The signed difference from the center of the window, in milliseconds.</param>
        /// <param name="isEx">Whether the entire hit window gives Critical Perfect.</param>
        /// <returns>The timing grade.</returns>
        internal static JudgeGrade JudgeTap(float diffMs, bool isEx)
        {
            return diffMs switch
            {
                < -9 * FrameMs => JudgeGrade.TooFast,
                > 9 * FrameMs => JudgeGrade.Miss,
                _ when isEx => JudgeGrade.Perfect,
                < -6 * FrameMs => JudgeGrade.FastGood,
                < -5 * FrameMs => JudgeGrade.FastGreat3rd,
                < -4 * FrameMs => JudgeGrade.FastGreat2nd,
                < -3 * FrameMs => JudgeGrade.FastGreat,
                < -2 * FrameMs => JudgeGrade.FastPerfect3rd,
                < -FrameMs => JudgeGrade.FastPerfect2nd,
                <= FrameMs => JudgeGrade.Perfect,
                <= 2 * FrameMs => JudgeGrade.LatePerfect2nd,
                <= 3 * FrameMs => JudgeGrade.LatePerfect3rd,
                <= 4 * FrameMs => JudgeGrade.LateGreat,
                <= 5 * FrameMs => JudgeGrade.LateGreat2nd,
                <= 6 * FrameMs => JudgeGrade.LateGreat3rd,
                _ => JudgeGrade.LateGood
            };
        }

        /// <summary>Grades slide completion using the last-area wait time and the symmetric fallback table.</summary>
        /// <param name="diffMs">The signed timing difference from the slide's judgment point.</param>
        /// <param name="waitMs">The duration of the final judgment area.</param>
        /// <returns>The slide completion grade.</returns>
        internal static JudgeGrade JudgeSlide(float diffMs, float waitMs)
        {
            var extension = waitMs / 4;
            if (diffMs >= MathF.Max(50 - 14 * FrameMs - extension, 50 - 36 * FrameMs) &&
                diffMs <= MathF.Min(50 + 14 * FrameMs + extension, 50 + 36 * FrameMs))
            {
                return JudgeGrade.Perfect;
            }

            return diffMs switch
            {
                < -36 * FrameMs => JudgeGrade.TooFast,
                < -26 * FrameMs => JudgeGrade.FastGood,
                < -22 * FrameMs => JudgeGrade.FastGreat3rd,
                < -18 * FrameMs => JudgeGrade.FastGreat2nd,
                < -14 * FrameMs => JudgeGrade.FastGreat,
                <= 14 * FrameMs => JudgeGrade.Perfect,
                <= 16 * FrameMs => JudgeGrade.LateGreat,
                <= 22 * FrameMs => JudgeGrade.LateGreat2nd,
                <= 26 * FrameMs => JudgeGrade.LateGreat3rd,
                <= 36 * FrameMs => JudgeGrade.LateGood,
                _ => JudgeGrade.Miss
            };
        }

        /// <summary>Updates cabinet hold press history for one frame and accumulates released duration only within the effective body.</summary>
        /// <param name="isHeadJudged">Whether head judgment (hit or too-late miss) has completed.</param>
        /// <param name="isPressed">Whether the hold's input is currently pressed.</param>
        /// <param name="inBodyWindow">Whether the current chart time lies within the effective body window.</param>
        /// <param name="deltaTimeSec">The duration of the current frame, in seconds.</param>
        /// <param name="useTimeGrace">True on Android to forgive up to 2/60 s; false on standalone to forgive 2 frames.</param>
        /// <param name="isHolding">Tracks whether the hold is currently treated as held, including release grace.</param>
        /// <param name="isActivated">Tracks whether the player activated the hold by hitting the head or holding after head judgment.</param>
        /// <param name="releasedFrames">Counts consecutive released frames while within release grace.</param>
        /// <param name="graceElapsedSec">Tracks elapsed release duration while within time-based release grace.</param>
        /// <param name="pendingReleaseSec">Buffers released duration inside the effective body until grace expires.</param>
        /// <param name="totalReleaseSec">Accumulates confirmed released duration inside the effective body.</param>
        /// <returns>True when the hold stays held (or within release grace), false when confirmed released.</returns>
        internal static bool AdvanceHoldBody(
            bool isHeadJudged,
            bool isPressed,
            bool inBodyWindow,
            float deltaTimeSec,
            bool useTimeGrace,
            ref bool isHolding,
            ref bool isActivated,
            ref int releasedFrames,
            ref float graceElapsedSec,
            ref float pendingReleaseSec,
            ref float totalReleaseSec)
        {
            if (isHeadJudged && isPressed)
            {
                isHolding = true;
                isActivated = true;
                releasedFrames = 0;
                graceElapsedSec = 0f;
                pendingReleaseSec = 0f;
                return true;
            }

            if (isHolding)
            {
                var isForgiven = useTimeGrace
                    ? graceElapsedSec < 2f / 60f
                    : releasedFrames < 2;
                if (isForgiven)
                {
                    releasedFrames++;
                    graceElapsedSec += deltaTimeSec;
                    if (inBodyWindow)
                    {
                        pendingReleaseSec += deltaTimeSec;
                    }
                    return true;
                }

                totalReleaseSec += pendingReleaseSec;
                pendingReleaseSec = 0f;
                graceElapsedSec = 0f;
                releasedFrames = 0;
                isHolding = false;
            }

            if (inBodyWindow)
            {
                totalReleaseSec += deltaTimeSec;
            }
            return false;
        }

        /// <summary>Applies the cabinet hold release buckets to the original head grade.</summary>
        /// <param name="head">The original head grade.</param>
        /// <param name="bodySec">The duration eligible for hold judgment.</param>
        /// <param name="releaseSec">The cumulative released duration within the body.</param>
        /// <param name="bodyOn">Whether the player activated the hold.</param>
        /// <returns>The final hold grade.</returns>
        internal static JudgeGrade JudgeHold(JudgeGrade head, float bodySec, float releaseSec, bool bodyOn)
        {
            if (bodySec <= 0)
            {
                return head;
            }

            var releasePercent = bodyOn ? MathF.Ceiling(releaseSec / bodySec * 100f) : 100f;
            if (releasePercent > 95 && head is JudgeGrade.TooFast or JudgeGrade.Miss)
            {
                return head;
            }
            if (releasePercent > 67)
            {
                return head > JudgeGrade.Perfect ? JudgeGrade.FastGood : JudgeGrade.LateGood;
            }
            if (releasePercent > 33)
            {
                return head switch
                {
                    >= JudgeGrade.FastGood => JudgeGrade.FastGood,
                    > JudgeGrade.Perfect => JudgeGrade.FastGreat,
                    > JudgeGrade.LateGood => JudgeGrade.LateGreat,
                    _ => JudgeGrade.LateGood
                };
            }

            return head switch
            {
                JudgeGrade.TooFast => JudgeGrade.FastGood,
                >= JudgeGrade.FastGreat => JudgeGrade.FastGreat,
                > JudgeGrade.Perfect => JudgeGrade.FastPerfect2nd,
                JudgeGrade.Perfect => releasePercent == 0 ? JudgeGrade.Perfect : JudgeGrade.LatePerfect2nd,
                >= JudgeGrade.LatePerfect3rd => JudgeGrade.LatePerfect2nd,
                > JudgeGrade.Miss => JudgeGrade.LateGreat,
                _ => JudgeGrade.LateGood
            };
        }
    }
}
