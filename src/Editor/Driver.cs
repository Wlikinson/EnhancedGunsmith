using System;
using UnityEngine;

namespace EnhancedGunsmith;

// All state lives outside the injected MonoBehaviour; follow the native preview in LateUpdate.
public sealed class Driver : MonoBehaviour
{
    public Driver(IntPtr pointer) : base(pointer) { }

    public void LateUpdate() => Workbench.LateTick();

    private static float nextLanguageCheck;

    public void Update()
    {
        // Plugin.Load runs before EFT loads its language. Don't force creation of
        // the localization singleton (its constructor loads the game's fonts).
        if (Time.unscaledTime >= nextLanguageCheck)
        {
            nextLanguageCheck = Time.unscaledTime + .5f;
            try { MenuText.Update(ModuleSettings.File, EFT.LocalizationManager._instance?.Culture); }
            catch (Exception e) { Plugin.Warn("language", e); }
        }

        try
        {
            Workbench.Tick();
        }
        catch (Exception e)
        {
            Plugin.Warn("update", e);
        }
    }
}
