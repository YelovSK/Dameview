namespace Dameview.Viewing;

/// <summary>How opening the requested image or folder is going.</summary>
/// <param name="Message">What to tell the user, or null when there is nothing to say.</param>
internal closed record LoadStatus(string? Message)
{
    internal sealed record Idle() : LoadStatus((string?)null);

    internal sealed record Loading(string Message) : LoadStatus(Message);

    internal sealed record Failed(string Message) : LoadStatus(Message);
}
