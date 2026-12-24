using Microsoft.OData.Client;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;

namespace Hamr.Core
{
    /// <summary>
    /// Says in plain words why a volume's annotations could not be read.  The OData client puts the whole stack trace of a
    /// lost connection in its message, and a server's error page in another, so neither is fit to show.
    /// </summary>
    public static class VolumeReadFailure
    {
        /// <summary>What happened and what to do next, or null when <paramref name="error"/> is not about reading a volume.</summary>
        /// <param name="error">What the load threw.</param>
        /// <param name="volume">The volume's name as the person knows it; null when unknown.</param>
        public static string Message(Exception error, string volume)
        {
            string name = string.IsNullOrWhiteSpace(volume) ? "the volume" : volume;
            foreach (Exception ex in Causes(error))
            {
                switch (ex)
                {
                    case DataServiceTransportException or HttpRequestException { StatusCode: null } or WebException:
                        return $"Hamr could not reach the server of {name}. Check your internet connection, and your VPN if the volume needs one, then press Mesh again.";
                    case HttpRequestException http:
                        return Answered((int)http.StatusCode, name);
                    case DataServiceQueryException { Response: { } response }:
                        return Answered(response.StatusCode, name);
                    case DataServiceClientException client:
                        return Answered(client.StatusCode, name);
                }
            }

            return null;
        }

        static string Answered(int status, string name) => (HttpStatusCode)status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                $"The server of {name} does not let Hamr read its annotations (HTTP {status}). Ask the people who run the volume for access.",
            HttpStatusCode.NotFound =>
                $"The server has no annotations at the address of {name} (HTTP {status}). Check the volume, or pick it from the list.",
            >= HttpStatusCode.BadRequest =>
                $"The server of {name} reported an error (HTTP {status}). Try again in a few minutes. If it goes on, tell the people who run the volume.",
            _ => $"The address of {name} answered with something other than annotations. Check the volume, or pick it from the list."
        };

        static IEnumerable<Exception> Causes(Exception error)
        {
            for (Exception ex = error; ex is not null; ex = ex.InnerException)
                yield return ex;
        }
    }
}
