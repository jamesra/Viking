using System;
using System.ServiceModel;

namespace WebAnnotation.UI
{
    /// <summary>
    /// Builds the text shown when the annotation server refuses a request: what failed and what the user can do first,
    /// then the server's own reason, so the technical detail stays available but secondary.
    /// </summary>
    internal static class ServerErrorText
    {
        /// <summary>
        /// The most specific reason the exception carries. A WCF fault from the annotation server wraps the
        /// server-side exception in <see cref="ExceptionDetail"/>; its inner exception, when present, holds the real reason.
        /// </summary>
        public static string Reason(Exception ex)
        {
            if (ex is FaultException<ExceptionDetail> fe && fe.Detail != null)
                return fe.Detail.InnerException?.Message ?? fe.Detail.Message;

            return ex?.Message ?? "No reason was given.";
        }

        /// <summary>Joins the plain-language summary, the next step and the server's reason into one message.</summary>
        public static string Format(string whatHappened, string nextStep, Exception ex)
            => $"{whatHappened}\r\n\r\n{nextStep}\r\n\r\nServer's reason: {Reason(ex)}";
    }
}
