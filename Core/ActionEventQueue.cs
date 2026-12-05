using System.Collections.Concurrent;

namespace XSkillSpeak.Core;

public sealed class ActionEventQueue<T>
{
    public const int MaxPerFrame = 32;
    private readonly ConcurrentQueue<T> pending = new();

    public void Enqueue(T value) => pending.Enqueue(value);
    public void Clear() => pending.Clear();

    public IEnumerable<T> ReadFrame()
    {
        // Commands can synchronously enqueue another input. Consume only the events
        // present at the start of this pass so a self-trigger yields to the next frame.
        var remaining = Math.Min(MaxPerFrame, pending.Count);
        while (remaining-- > 0 && pending.TryDequeue(out var value)) yield return value;
    }
}
