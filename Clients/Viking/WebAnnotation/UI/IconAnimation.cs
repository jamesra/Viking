using System;
using System.Collections.Generic;
using System.Linq;

namespace WebAnnotation.UI
{
    /// <summary>
    /// One value easing from where it is to a target over a set time (smoothstep), for small icon animations such as an eye
    /// opening and closing. Ask for <see cref="Value"/> each frame and keep requesting frames while <see cref="IsRunning"/>.
    /// </summary>
    internal sealed class IconTween(double initial, Func<DateTime> utcNow)
    {
        private double from = initial;
        private double to = initial;
        private DateTime start = DateTime.MinValue;
        private TimeSpan length = TimeSpan.Zero;

        /// <summary>Where the value is heading.</summary>
        public double Target => to;

        /// <summary>The value now.</summary>
        public double Value => ValueAt(utcNow());

        /// <summary>True while the value is still moving.</summary>
        public bool IsRunning => utcNow() < start + length;

        private double ValueAt(DateTime now)
        {
            if (length <= TimeSpan.Zero || now >= start + length)
                return to;

            double t = Math.Max(0.0, (now - start).TotalMilliseconds / length.TotalMilliseconds);
            double eased = t * t * (3 - 2 * t);
            return from + (to - from) * eased;
        }

        /// <summary>
        /// Starts moving from the current value to <paramref name="target"/> over <paramref name="duration"/> (zero or less
        /// jumps). Asking for the target it already has changes nothing, so a running animation keeps its own time.
        /// </summary>
        public void AnimateTo(double target, TimeSpan duration)
        {
            if (target == to)
                return;

            DateTime now = utcNow();
            from = ValueAt(now);
            to = target;
            start = now;
            length = duration > TimeSpan.Zero ? duration : TimeSpan.Zero;
        }
    }

    /// <summary>
    /// A set of <see cref="IconTween"/>s keyed by the thing each icon belongs to (a location ID). Keys at rest at the
    /// resting value are dropped, so the set holds only icons that are animating or held away from rest.
    /// </summary>
    internal sealed class IconAnimations<TKey>(double rest, Func<DateTime> utcNow) where TKey : notnull
    {
        private readonly Dictionary<TKey, IconTween> tweens = [];

        public IconAnimations(double rest) : this(rest, () => DateTime.UtcNow)
        {
        }

        /// <summary>The value for <paramref name="key"/> now: the resting value when it has no animation.</summary>
        public double Value(TKey key) => tweens.TryGetValue(key, out IconTween? tween) ? tween.Value : rest;

        /// <summary>Moves <paramref name="key"/>'s value towards <paramref name="target"/>; see <see cref="IconTween.AnimateTo"/>.</summary>
        public void AnimateTo(TKey key, double target, TimeSpan duration)
        {
            if (!tweens.TryGetValue(key, out IconTween? tween))
            {
                if (target == rest)
                    return;

                tween = new IconTween(rest, utcNow);
                tweens[key] = tween;
            }

            tween.AnimateTo(target, duration);
        }

        /// <summary>The key's target, or the resting value.</summary>
        public double Target(TKey key) => tweens.TryGetValue(key, out IconTween? tween) ? tween.Target : rest;

        /// <summary>True while any icon is moving; drops icons that have come to rest.</summary>
        public bool AnyRunning()
        {
            foreach (TKey key in tweens.Where(p => !p.Value.IsRunning && p.Value.Target == rest).Select(p => p.Key).ToList())
                tweens.Remove(key);

            return tweens.Values.Any(t => t.IsRunning);
        }
    }
}
