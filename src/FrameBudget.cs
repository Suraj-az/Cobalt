using System;

namespace CobaltPlayer
{
    // Reserve at least the current frame, even if it exceeds one view's share.
    internal struct FrameBudget
    {
        public readonly int Ahead, Behind;
        public FrameBudget(int mb, int streams, long frameBytes)
        {
            long share = Math.Max(32, Math.Min(4096, mb)) * 1048576L / Math.Max(1, streams);
            int slots = (int)Math.Max(1, Math.Min(84, share / Math.Max(1, frameBytes)));
            Behind = slots / 7;
            Ahead = slots - Behind;
        }

        public bool Keep(int key, int head, int lo, int hi, bool loop, int direction)
        {
            int distance = (key - head) * direction;
            if (loop && distance < -Behind && key >= lo && key <= hi && head >= lo && head <= hi)
                distance += hi - lo + 1;
            return distance >= -Behind && distance < Ahead;
        }
    }
}
