using System;
using System.Net;

namespace ChecklistBridge.Core.Services;

public class OneSApiException : Exception
{
    public HttpStatusCode? StatusCode { get; }

    public OneSApiException(string message, HttpStatusCode? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }
}
