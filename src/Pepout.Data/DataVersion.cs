using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Pepout.Data;

/// <summary>Zählt jede gespeicherte Änderung hoch. Zwischengespeicherte Auswertungen merken sich den Stand und laden bei Änderung neu.</summary>
public static class DataVersion
{
    private static long _current;
    public static long Current => Interlocked.Read(ref _current);
    public static void Bump() => Interlocked.Increment(ref _current);
}

/// <summary>Erhöht den <see cref="DataVersion"/>-Zähler nach jedem erfolgreichen Speichern.</summary>
public sealed class DataVersionInterceptor : SaveChangesInterceptor
{
    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        DataVersion.Bump();
        return base.SavedChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        DataVersion.Bump();
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }
}
