#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Samples the latest DAO report and stages its touch state for the next gameplay frame.</summary>
    internal struct DaoTouchFrame
    {
        /// <summary>The two physical bits that share the logical center zone.</summary>
        private const ulong CenterBits = 3UL << 16;

        /// <summary>The most recent filtered physical sample.</summary>
        private ulong _now;

        /// <summary>The filtered physical sample before <see cref="_now"/>.</summary>
        private ulong _last;

        /// <summary>The rising edges produced by the most recent sample.</summary>
        private ulong _pressed;

        /// <summary>Gets the logical held state available to gameplay.</summary>
        internal ulong Held { get; private set; }

        /// <summary>Gets the logical rising edges available to gameplay this frame.</summary>
        internal ulong Pressed { get; private set; }

        /// <summary>Gets the latest filtered levels used for hold bodies.</summary>
        internal ulong Current => MergeCenter(_now);

        /// <summary>Publishes the previous frame and filters the sampled contacts for the next one.</summary>
        /// <param name="report">The bitwise-OR of all 34 physical sensor levels received since the previous frame.</param>
        /// <param name="hasReport">Whether any report arrived since the previous frame.</param>
        internal void Advance(ulong report, bool hasReport)
        {
            Held = MergeCenter(_now);
            Pressed = MergeCenter(_pressed);
            _pressed = 0;
            if (!hasReport)
            {
                return;
            }

            // A sampled ON–OFF–ON rebound must stay on for a further sample before it can trigger.
            var next = report & ~(_last & ~_now);
            _pressed = next & ~_now;
            _last = _now;
            _now = next;
        }

        /// <summary>Merges C1/C2 and moves D/E down one bit to match the logical sensor indices.</summary>
        /// <param name="physical">A bitset in physical report order.</param>
        /// <returns>The matching 33 logical bits.</returns>
        private static ulong MergeCenter(ulong physical)
        {
            return (physical & 0xffffUL) | ((physical & CenterBits) != 0 ? 1UL << 16 : 0UL) |
                ((physical >> 1) & ~0x1ffffUL);
        }
    }
}
