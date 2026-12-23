using System;
using System.Threading;

namespace AnnotationVizLib.OData
{
    /// <summary>
    /// How far a structure load has come, for a progress bar.  <see cref="ODataMorphologyFactory"/> writes it from its
    /// worker threads and a window polls it.  Each location counts twice: once when it is downloaded and once when the
    /// location links of its structure are, because a cell's many small link requests take most of the time.
    /// </summary>
    public sealed class MorphologyLoadProgress
    {
        const long UnknownTotal = -1;
        const int StepsPerLocation = 2;

        long _expectedLocations = UnknownTotal;
        long _stepsDone;

        /// <summary>Done, from 0 to 1; null until the service has said how many locations to expect.</summary>
        public double? Fraction
        {
            get
            {
                long expected = Interlocked.Read(ref _expectedLocations);
                //Structures nested deeper than children are not in the total, so stop at 1.
                return expected <= 0
                    ? null
                    : Math.Min(1.0, (double)Interlocked.Read(ref _stepsDone) / (expected * StepsPerLocation));
            }
        }

        public void ExpectLocations(long count) => Interlocked.Exchange(ref _expectedLocations, count);

        public void LocationsDownloaded(int count) => Interlocked.Add(ref _stepsDone, count);

        public void LocationsLinked(int count) => Interlocked.Add(ref _stepsDone, count);
    }
}
