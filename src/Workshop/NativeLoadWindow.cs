namespace EnhancedGunsmith;

// Time-based gates only. Map ownership stays with EFT; no task continuations touch Unity.
internal sealed class NativeLoadWindow(float opened)
{
    private const float Timeout = 45f;
    private const float SceneInterval = .05f;
    private const float MergedSearchInterval = .5f;
    private float nextScene, nextSearch;

    internal bool Expired(float now) => now - opened >= Timeout;

    internal bool ProbeScene(float now)
    {
        if (now < nextScene && !Expired(now)) return false;
        nextScene = now + SceneInterval;
        return true;
    }

    // Only used for maps merged into a different scene. This enumerates game objects.
    internal bool SearchMerged(float now)
    {
        if (now < nextSearch) return false;
        nextSearch = now + MergedSearchInterval;
        return true;
    }
}
