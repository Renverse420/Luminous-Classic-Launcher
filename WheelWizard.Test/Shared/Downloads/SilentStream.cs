namespace WheelWizard.Test.Shared.Downloads;

/// <summary>What has come so far, and then nothing any more, not even an end.</summary>
internal sealed class SilentStream(byte[] beginning) : MemoryStream(beginning)
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (await base.ReadAsync(buffer, cancellationToken) is > 0 and var count)
            return count;
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return 0;
    }
}
