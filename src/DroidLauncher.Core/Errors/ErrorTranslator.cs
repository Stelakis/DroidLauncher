using System.ComponentModel;
using System.Net.Http;
using System.Security.Cryptography;

namespace DroidLauncher.Core.Errors;

/// <summary>
/// Turns any exception into one friendly sentence for the UI.
/// The real exception is logged separately by the caller.
/// </summary>
public static class ErrorTranslator
{
    public static string ToUserMessage(Exception ex) => ex switch
    {
        DroidLauncherException d => d.UserMessage,
        OperationCanceledException => "The operation was cancelled.",
        HttpRequestException => "Could not download from Google's servers. Check your internet connection and try again.",
        CryptographicException => "A downloaded file failed its integrity check. Please try again.",
        UnauthorizedAccessException => "Windows denied access to a file or folder. Make sure it isn't open in another program and that you have write permission.",
        IOException io when io.HResult == unchecked((int)0x80070070) => "There isn't enough free disk space.",
        IOException => "A file operation failed. See the log for details.",
        Win32Exception w when w.NativeErrorCode == 2 => "A required program could not be found. Re-run the setup checks.",
        AggregateException { InnerExceptions.Count: 1 } a => ToUserMessage(a.InnerExceptions[0]),
        _ => "Something unexpected went wrong. The details are in the log panel.",
    };
}
