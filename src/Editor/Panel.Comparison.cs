using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EnhancedGunsmith;

internal sealed partial class Panel
{
    private string StatTitle(Stat stat) => stat switch
    {
        Stat.ErgonomicWeight => Pick("真实人机重", "Evo Ergo Weight"),
        Stat.RecolDispersion => Pick("后坐角散布", "Angular Spread"),
        Stat.RecoilCategoryMultiplierHandRotation => Pick("手部类别倍率", "Hand Category"),
        Stat.RecoilDampingHandRotation => Pick("旋转速度留存", "Spin Retention"),
        Stat.RecoilReturnSpeedHandRotation => Pick("手部回正速度", "Return Speed"),
        Stat.RecoilReturnPathDampingHandRotation => Pick("回正冲量留存", "Path Retention"),
        Stat.RecoilCamera => Pick("镜头后坐", "Camera Kick"),
        Stat.RecoilStableIndexShot => Pick("进入稳定段发数", "Stable Shot Index"),
        Stat.AimingSpeed => Pick("据枪速度倍率", "ADS Speed Mult"),
        Stat.DrawSpeed => Pick("切枪速度倍率", "Draw Speed Mult"),
        _ => stat.ToString()
    };

    // Mirrors Tarkov CharacteristicPanel.Update() alpha blink (0.2..0.6 over 0.5s period).
    internal void TickBlink()
    {
        if (!root || !root.activeSelf || !expanded)
        {
            return;
        }

        blinkPhase += Time.unscaledDeltaTime / BlinkPeriod * BlinkDeltaAlpha;
        float alpha = BlinkMinAlpha + Mathf.PingPong(blinkPhase, BlinkDeltaAlpha);
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (!row.Comparing || !row.CompareImage)
            {
                continue;
            }

            var c = row.CompareBaseColor;
            c.a = alpha;
            row.CompareImage.color = c;
        }
    }

    internal void Render(Result current, Result? hovered, string status, string background, float? overswing)
    {
        var scale = Rules.Specs[(int)Stat.ErgonomicWeight];
        bool showMarker = overswing is float value && value >= scale.BarMin && value <= scale.BarMax;
        if (showMarker)
        {
            float x = scale.Normalize(overswing.Value);
            overswingTick.anchorMin = new Vector2(x, 0f);
            overswingTick.anchorMax = new Vector2(x, 1f);
        }
        if (overswingTick.gameObject.activeSelf != showMarker) overswingTick.gameObject.SetActive(showMarker);

        var cmp = hovered ?? current;
        bool hasAnyDiff = false;

        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            int idx = (int)row.Stat;
            var spec = Rules.Specs[idx];

            float baseVal = current.Base[idx];
            float curVal = current.Effective[idx];
            float cmpVal = cmp.Effective[idx];

            float cmpDiff = cmpVal - curVal;
            // A real camera gain in the soft tail can be smaller than the usual
            // noise threshold. Keep the tolerance for live weight calculations.
            bool comparing = row.Stat == Stat.RecoilCamera ? cmpDiff != 0f : Math.Abs(cmpDiff) > 1e-5f;
            if (comparing)
            {
                hasAnyDiff = true;
            }

            // Camera kick can be signed. Compare its magnitude, but display the actual
            // signed value and delta so they still match the template and runtime log.
            float nBase = spec.Normalize(row.Stat == Stat.RecoilCamera ? Math.Abs(baseVal) : baseVal);
            float nCur = spec.Normalize(row.Stat == Stat.RecoilCamera ? Math.Abs(curVal) : curVal);
            float nCmp = spec.Normalize(row.Stat == Stat.RecoilCamera ? Math.Abs(cmpVal) : cmpVal);

            // Mod delta appearance (solid AddSprite for increase, diagonal SubSprite for decrease).
            bool modBetter = spec.Improves(row.Stat, baseVal, curVal);
            row.DeltaImage.color = modBetter ? addColor : subColor;
            if (nCur < nBase && subSprite)
            {
                row.DeltaImage.sprite = subSprite;
                row.DeltaImage.type = subSpriteType;
            }
            else
            {
                row.DeltaImage.sprite = addSprite;
                row.DeltaImage.type = Image.Type.Simple;
            }

            row.Comparing = comparing;
            if (comparing)
            {
                bool cmpBetter = spec.Improves(row.Stat, curVal, cmpVal);
                row.CompareBaseColor = cmpBetter ? addColor : subColor;
                row.CompareImage.sprite = addSprite;
                row.CompareImage.type = Image.Type.Simple;

                float commonLo = Math.Min(Math.Min(nBase, nCur), nCmp);
                SetRange(row.CurrentRect, 0f, commonLo);

                if (nCmp >= nCur)
                {
                    SetRange(row.DeltaRect, commonLo, nCur);
                    SetRange(row.CompareRect, nCur, nCmp);
                }
                else
                {
                    SetRange(row.DeltaRect, commonLo, nCmp);
                    SetRange(row.CompareRect, nCmp, nCur);
                }

                row.DeltaRect.gameObject.SetActive(Math.Abs(row.DeltaRect.anchorMax.x - row.DeltaRect.anchorMin.x) > 0.001f);
                row.CompareRect.gameObject.SetActive(true);
            }
            else
            {
                row.CompareRect.gameObject.SetActive(false);
                float lo = Math.Min(nBase, nCur);
                float hi = Math.Max(nBase, nCur);
                SetRange(row.CurrentRect, 0f, lo);
                SetRange(row.DeltaRect, lo, hi);
                row.DeltaRect.gameObject.SetActive(hi - lo > 0.001f);
            }

            string text = FormatValue(curVal) + spec.Suffix;
            if (comparing)
            {
                string sign = cmpDiff > 0f ? "+" : "";
                text += "(" + sign + FormatValue(cmpDiff) + ")";
            }

            SetText(row.ValueText, text);
            row.ValueText.color = TextMain;
        }

        string modeTag = Plugin.RecoilEnabled
            ? (hasAnyDiff ? Pick("预览对比", "COMPARE") : Pick("命中 ", "MATCH ") + current.Matches.ToString("D2"))
            : Pick("仅预览", "PREVIEW");
        SetText(headerBadge, modeTag);

        string bias = Plugin.Configured.RecoilBias == null ? ""
            : $"    {Pick("后坐偏置", "BIAS")} x{current.Factor.ToString("0.00", CultureInfo.InvariantCulture)}";
        string fallback =
            $"{Pick("复位", "RESET")}: {Hotkeys.ResetPose.Label}    {Pick("背景", "BG")}: {Hotkeys.Background.Label} ({background}){bias}\n"
            + $"{Pick("暂存", "RAM")}: {Hotkeys.Store.Label} ({(Preset.Stored ? "01" : "--")})    "
            + $"{Pick("召回", "CALL")}: {Hotkeys.Recall.Label}"
            + (PreviewOrbit.Installed ? Pick("  左拖转枪 右拖环视 滚轮缩放", "  L:Spin R:Orbit Wheel:Zoom") : "");
        SetText(footerText, status.Length > 0 ? status : fallback);
    }

    private string Pick(string cn, string en) => zh ? cn : en;

    private static void SetRange(RectTransform rect, float minX, float maxX)
    {
        float a = Math.Clamp(minX, 0f, 1f);
        float b = Math.Clamp(maxX, a, 1f);
        rect.anchorMin = new Vector2(a, 0f);
        rect.anchorMax = new Vector2(b, 1f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void SetText(TMP_Text text, string value)
    {
        if (text && text.text != value)
        {
            text.text = value;
        }
    }

    private static string FormatValue(float value)
    {
        string format = Math.Abs(value) switch
        {
            >= 10f => "0.##",
            > 0f and < .000001f => "0.#E+0",
            > 0f and < .0001f => "0.######",
            _ => "0.####"
        };
        return value.ToString(format, CultureInfo.InvariantCulture);
    }
}
