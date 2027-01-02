namespace Dameview.Tests;

internal sealed class PostingSynchronizationContext(Action<Action> post) : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => post(() => d(state));

    public override SynchronizationContext CreateCopy() => this;
}
