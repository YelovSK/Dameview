using System.Diagnostics.CodeAnalysis;
using Dameview.Win32.Input;

namespace Dameview.Commands;

internal sealed class ViewerKeyBindings : IEquatable<ViewerKeyBindings>
{
    internal static ViewerKeyBindings Defaults { get; } = new([]);

    private readonly Dictionary<Command, ViewerCommandShortcut[]> _overrides = [];
    private readonly Dictionary<(CommandScope, ViewerCommandShortcut), Command> _owners = [];

    private ViewerKeyBindings(
        IEnumerable<KeyValuePair<Command, ViewerCommandShortcut[]>> assignments,
        Action<Command, ViewerCommandShortcut>? onConflict = null)
    {
        foreach ((Command command, ViewerCommandShortcut[] requested) in assignments)
        {
            List<ViewerCommandShortcut> assigned = [];
            foreach (ViewerCommandShortcut shortcut in requested)
            {
                (CommandScope, ViewerCommandShortcut) key = (command.Scope, shortcut);
                if (_owners.TryAdd(key, command))
                {
                    assigned.Add(shortcut);
                }
                else if (_owners[key] != command)
                {
                    onConflict?.Invoke(command, shortcut);
                }
            }

            if (!assigned.SequenceEqual(command.DefaultShortcuts))
            {
                _overrides.Add(command, [.. assigned]);
            }
        }

        // A displaced default comes back as soon as the override claiming it is gone.
        foreach (Command command in AppCommands.All)
        {
            if (_overrides.ContainsKey(command))
            {
                continue;
            }

            foreach (ViewerCommandShortcut shortcut in command.DefaultShortcuts)
            {
                _owners.TryAdd((command.Scope, shortcut), command);
            }
        }
    }

    internal static ViewerKeyBindings FromOverrides(
        Func<Command, ViewerCommandShortcut[]?> getOverride,
        Action<Command, ViewerCommandShortcut> onConflict)
    {
        List<KeyValuePair<Command, ViewerCommandShortcut[]>> overrides = [];
        foreach (Command command in AppCommands.All)
        {
            // Older files list the defaults too. Only custom assignments get priority.
            if (getOverride(command) is { } shortcuts && !shortcuts.Distinct().SequenceEqual(command.DefaultShortcuts))
            {
                overrides.Add(new(command, shortcuts));
            }
        }

        return overrides.Count == 0 ? Defaults : new(overrides, onConflict);
    }

    internal IReadOnlyList<ViewerCommandShortcut>? GetOverride(Command command) =>
        _overrides.GetValueOrDefault(command);

    internal IReadOnlyList<ViewerCommandShortcut> GetShortcuts(Command command) =>
        GetOverride(command) ?? [.. command.DefaultShortcuts.Where(
            shortcut => _owners[(command.Scope, shortcut)] == command)];

    internal bool HasDefaultShortcuts(Command command) =>
        GetShortcuts(command).SequenceEqual(command.DefaultShortcuts);

    internal bool TryGetCommand(
        CommandScope scope,
        WindowKeyEvent input,
        [NotNullWhen(true)] out Command? command) =>
        _owners.TryGetValue((scope, new ViewerCommandShortcut(input.Key, input.Control, input.Shift)), out command);

    internal ViewerKeyBindings WithShortcuts(
        Command command,
        IEnumerable<ViewerCommandShortcut> shortcuts)
    {
        // The command being edited gets first pick, even when reclaiming its own default.
        return new ViewerKeyBindings(_overrides
            .Where(pair => pair.Key != command)
            .Prepend(new(command, [.. shortcuts])));
    }

    /// <summary>Gives a command its defaults back, taking them from any command that claimed them since.</summary>
    internal ViewerKeyBindings WithDefaultShortcuts(Command command) => WithShortcuts(command, command.DefaultShortcuts);

    public bool Equals(ViewerKeyBindings? other)
    {
        if (other is null || _overrides.Count != other._overrides.Count)
        {
            return false;
        }

        foreach ((Command command, ViewerCommandShortcut[] shortcuts) in _overrides)
        {
            if (!other._overrides.TryGetValue(command, out ViewerCommandShortcut[]? others)
                || !shortcuts.AsSpan().SequenceEqual(others))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as ViewerKeyBindings);

    public override int GetHashCode()
    {
        // Order-independent so it matches Equals, which does not care about command order.
        int hash = _overrides.Count;
        foreach ((Command command, ViewerCommandShortcut[] shortcuts) in _overrides)
        {
            hash ^= HashCode.Combine(command, shortcuts.Length);
        }

        return hash;
    }
}
