namespace DroidLauncher.Core.Errors;

/// <summary>
/// An expected failure with a message that is safe and useful to show to the user.
/// Technical details (tool output, exit codes) go in <see cref="Exception.Message"/> / InnerException
/// and end up in the log only.
/// </summary>
public class DroidLauncherException : Exception
{
    public string UserMessage { get; }

    public DroidLauncherException(string userMessage, string? technicalDetail = null, Exception? inner = null)
        : base(technicalDetail ?? userMessage, inner)
    {
        UserMessage = userMessage;
    }
}
