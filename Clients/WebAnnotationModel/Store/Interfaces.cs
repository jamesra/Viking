using System;
using System.Collections.Generic;
using System.Threading;

namespace WebAnnotationModel
{

    public interface IRegionQuery<KEY, OBJECT>
        where KEY : struct
        where OBJECT : class
    {
        /// <summary>
        /// Return only objects already known on the client
        /// </summary>
        /// <param name="SectionNumber"></param>
        /// <param name="bounds"></param>
        /// <param name="MinRadius"></param>
        /// <param name="LastQueryUtc"></param>
        /// <returns></returns>
        ICollection<OBJECT> GetLocalObjectsInRegion(long SectionNumber, Geometry.Rectangle bounds, double MinRadius);

        /// <summary>
        /// Return objects from the server
        /// </summary>
        /// <param name="SectionNumber"></param>
        /// <param name="bounds"></param>
        /// <param name="MinRadius"></param>
        /// <param name="LastQueryUtc"></param>
        /// <returns></returns>
        ICollection<OBJECT> GetObjectsInRegion(long SectionNumber, Geometry.Rectangle bounds, double MinRadius, DateTime? LastQueryUtc);

        MixedLocalAndRemoteQueryResults<KEY, OBJECT> GetObjectsInRegionAsync(long SectionNumber, Geometry.Rectangle bounds, double MinRadius, DateTime? LastQueryUtc, Action<ICollection<OBJECT>> OnLoadedCallback, CancellationToken token = default);
    }
}
