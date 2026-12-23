namespace WheelWizard.UI.Test;

internal static class UiTestWait
{
    /// <summary>
    /// Waits until <paramref name="condition"/> is true, for at most about five seconds, and tells whether it became true.
    /// On a busy machine an animation ends well after the time it is set to take, so a fixed wait fails there at random.
    /// </summary>
    public static async Task<bool> UntilAsync(Func<bool> condition)
    {
        for (var tries = 0; tries < 500 && !condition(); tries++)
            await Task.Delay(10);
        return condition();
    }
}
