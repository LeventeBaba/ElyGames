namespace ElyGames.Backend.Tests.Fakes;

internal sealed class ManualEmailRetryClock : TimeProvider
{
    private long _utcTicks = DateTimeOffset.UtcNow.UtcTicks;


    public override DateTimeOffset GetUtcNow()
    {
        return new DateTimeOffset(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);
    }


    public void Advance(TimeSpan interval)
    {
        Interlocked.Add(ref _utcTicks, interval.Ticks);
    }
}
