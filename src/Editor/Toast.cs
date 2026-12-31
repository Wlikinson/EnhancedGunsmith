using System;
using EFT;
using EFT.Communications;

namespace EnhancedGunsmith;

internal static class Toast
{
    internal static void Show(string message, bool warning = false)
    {
        try
        {
            if (warning)
            {
                NotificationManager.DisplaySingletonWarningNotification(message, ENotificationDurationType.Default);
            }
            else
            {
                NotificationManager.DisplayMessageNotification(
                    message,
                    ENotificationDurationType.Default,
                    ENotificationIconType.Default,
                    null,
                    true);
            }
        }
        catch (Exception e)
        {
            Plugin.Warn("toast", e);
        }
    }
}
