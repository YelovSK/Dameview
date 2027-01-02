namespace Dameview.Viewing;

/// <summary>How opening the requested image or folder is going.</summary>
/// <param name="Message">What to tell the user, or null when there is nothing to say.</param>
public closed record LoadStatus(string? Message)
{
    internal sealed record Idle() : LoadStatus((string?)null);

    public sealed record Loading(string Message) : LoadStatus(Message);

    public sealed record Failed(string Message) : LoadStatus(Message);
}
