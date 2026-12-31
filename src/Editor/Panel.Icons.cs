using System;
using EFT.InventoryLogic;
using EFT.UI;
using UnityEngine;

namespace EnhancedGunsmith;

internal sealed partial class Panel
{
    private void CollectNativeIcons(CharacteristicsPanel native)
    {
        if (!native)
        {
            return;
        }

        void TryGrab(CompactCharacteristicPanel item)
        {
            if (!item || !item.Icon || !item.Icon.sprite || item.ItemAttribute == null)
            {
                return;
            }

            try
            {
                var id = item.ItemAttribute.Id;
                if (id != null && Enum.TryParse<EItemAttributeId>(id.ToString(), out var parsed))
                {
                    icons.TryAdd(parsed, item.Icon.sprite);
                }
            }
            catch
            {
                // Non-fatal; fallback procedural icon handles missing attribute icons.
            }
        }

        TryGrab(native._charWeight);
        TryGrab(native._charDurability);
        if (native._charPanelContainer)
        {
            foreach (var child in native._charPanelContainer.GetComponentsInChildren<CompactCharacteristicPanel>(true))
            {
                TryGrab(child);
            }
        }

        iconsPopulated = icons.Count >= 4;
    }

    internal void RefreshIconsIfNeeded(CharacteristicsPanel native)
    {
        if (iconsPopulated || !native)
        {
            return;
        }

        int before = icons.Count;
        CollectNativeIcons(native);
        if (icons.Count <= before)
        {
            return;
        }

        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i].IconImage)
            {
                rows[i].IconImage.sprite = IconFor(rows[i].Stat);
            }
        }
    }

    private Sprite IconFor(Stat stat)
    {
        EItemAttributeId preferred = stat switch
        {
            Stat.ErgonomicWeight => EItemAttributeId.Ergonomics,
            Stat.RecolDispersion => EItemAttributeId.CenterOfImpact,
            Stat.RecoilCategoryMultiplierHandRotation => EItemAttributeId.Recoil,
            Stat.RecoilDampingHandRotation => EItemAttributeId.Recoil,
            Stat.RecoilReturnSpeedHandRotation => EItemAttributeId.Velocity,
            Stat.RecoilReturnPathDampingHandRotation => EItemAttributeId.Recoil,
            Stat.RecoilCamera => EItemAttributeId.SightingRange,
            Stat.AimingSpeed => EItemAttributeId.SightingRange,
            Stat.DrawSpeed => EItemAttributeId.Ergonomics,
            _ => EItemAttributeId.Recoil
        };

        if (icons.TryGetValue(preferred, out var sprite) && sprite)
        {
            return sprite;
        }

        if (icons.TryGetValue(EItemAttributeId.Weight, out var weight) && weight && stat == Stat.ErgonomicWeight)
        {
            return weight;
        }

        return CreateGlyphSprite(stat);
    }

    private Sprite CreateDiagonalStripeSprite()
    {
        const int size = 16;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Point
        };
        var clear = new Color(1f, 1f, 1f, 0.16f);
        var stripe = new Color(1f, 1f, 1f, 0.85f);
        for (int py = 0; py < size; py++)
        {
            for (int px = 0; px < size; px++)
            {
                bool on = ((px + py) & 7) < 3;
                tex.SetPixel(px, py, on ? stripe : clear);
            }
        }

        tex.Apply(false, false);
        var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        proceduralTextures.Add(tex);
        proceduralSprites.Add(sprite);
        return sprite;
    }

    private Sprite CreateGlyphSprite(Stat stat)
    {
        const int size = 16;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point
        };
        var empty = new Color(0, 0, 0, 0);
        var ink = Color.white;

        for (int py = 0; py < size; py++)
        {
            for (int px = 0; px < size; px++)
            {
                bool draw = stat switch
                {
                    Stat.ErgonomicWeight => (px >= 5 && px <= 10 && py >= 10 && py <= 12)
                        || (px >= 7 && px <= 8 && py >= 3 && py <= 10)
                        || (py == 3 && px >= 4 && px <= 11),
                    Stat.RecoilCamera => (px == 3 || px == 12) && (py >= 4 && py <= 11)
                        || (py == 4 || py == 11) && (px >= 3 && px <= 12)
                        || (px >= 7 && px <= 8 && py >= 7 && py <= 8),
                    Stat.RecoilReturnSpeedHandRotation or Stat.AimingSpeed or Stat.DrawSpeed =>
                        (py >= 7 && py <= 8 && px >= 3 && px <= 12)
                        || (px == 10 && (py == 5 || py == 6 || py == 9 || py == 10))
                        || (px == 11 && (py == 6 || py == 9)),
                    _ => (py >= 7 && py <= 8 && px >= 3 && px <= 10)
                        || (px >= 12 && px <= 13 && py >= 4 && py <= 11)
                        || (px == 5 && (py == 6 || py == 9))
                };
                tex.SetPixel(px, py, draw ? ink : empty);
            }
        }

        tex.Apply(false, false);
        var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        proceduralTextures.Add(tex);
        proceduralSprites.Add(sprite);
        return sprite;
    }
}
