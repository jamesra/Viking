using System;

namespace VikingXNAGraphics
{
    /// <summary>
    /// The phase, 0 to 1 once a second, of animated lines and curves (link ribbons, line styles <c>Animated*</c>). It follows
    /// the wall clock, unless a clip recording sets <see cref="FixedSeconds"/> to its frame time, so a recorded frame's
    /// animation depends on the frame number alone and the clip plays at the speed Viking shows.
    /// </summary>
    public static class AnimationClock
    {
        /// <summary>When set, the time in seconds the animation shows instead of the wall clock.</summary>
        public static double? FixedSeconds { get; set; }

        /// <summary>
        /// True while a clip is recorded: transitions that ease over wall-clock time (the section number strip) jump to
        /// their end at once, so a frame never shows them half way.
        /// </summary>
        public static bool SnapTransitions { get; set; }

        /// <summary>The animation phase passed to the line and curve effects' <c>time</c> parameter.</summary>
        public static float Phase
        {
            get
            {
                double? fixedSeconds = FixedSeconds;
                if (fixedSeconds is double seconds)
                    return (float)(seconds - Math.Floor(seconds));

                return DateTime.UtcNow.Millisecond / 1000.0f;
            }
        }
    }
}
