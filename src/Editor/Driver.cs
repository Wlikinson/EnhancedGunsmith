using System;
using UnityEngine;

namespace EnhancedGunsmith;

// All state lives outside the injected MonoBehaviour; follow the native preview in LateUpdate.
public sealed class Driver : MonoBehaviour
{
    public Driver(IntPtr pointer) : base(pointer) { }

    public void LateUpdate() => Backdrop.LateTick(Workbench.Editor);

    public void Update()
    {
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
