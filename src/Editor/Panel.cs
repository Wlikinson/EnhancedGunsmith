using System;
using System.Collections.Generic;
using EFT.InventoryLogic;
using EFT.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace EnhancedGunsmith;

// Native Tarkov CharacteristicsPanel-styled overlay (expanded bar list + collapsed INFO tab).
// Borrows sprites, colors, and font directly from the live EditBuildScreen._characteristics prefab
// when available, and supports UIDragComponent dragging plus live hover comparison blinking.
internal sealed partial class Panel : IDisposable
{
    private int Width => zh ? 368 : 464;
    private const int HeaderHeight = 24;
    private const int RowHeight = 21;
    private const int RowGap = 6;
    private const int FooterHeight = 36;
    private const int Padding = 5;
    private const int RowInset = 6;

    private const float BlinkPeriod = 0.5f;
    private const float BlinkMinAlpha = 0.2f;
    private const float BlinkDeltaAlpha = 0.40000004f;

    private static readonly Color PanelBg = Rgb(0x090a09, 0.92f);
    private static readonly Color TrackBg = Rgb(0x101211, 0.95f);
    private static readonly Color RowBorder = Rgb(0x62696c, 0.85f);
    private static readonly Color CalibColor = Rgb(0xd2c49c, 0.42f);
    private static readonly Color TextMain = Rgb(0xe8e6df);
    private static readonly Color TextMuted = Rgb(0xa3a7a1);
    private static readonly Color TabBg = Rgb(0x050606, 0.94f);
    private static readonly Color TabHandle = Rgb(0xb9c0c2);
    private static readonly Color TabStripe = Rgb(0x2b2e2c);
    private static readonly Color TabInk = Rgb(0x0a0b0a);

    private readonly GameObject root;
    private readonly GameObject expandedRoot;
    private readonly GameObject collapsedRoot;
    private readonly TMP_Text nameSample, valueSample, infoSample;
    private readonly bool zh;
    private readonly bool showAnimRows;

    private readonly Color currentColor;
    private readonly Color addColor;
    private readonly Color subColor;
    private readonly Sprite borderSprite;
    private readonly Sprite currentSprite;
    private readonly Sprite addSprite;
    private readonly Sprite subSprite;
    private readonly Image.Type subSpriteType;
    private readonly Dictionary<EItemAttributeId, Sprite> icons = new();
    private bool iconsPopulated;

    private readonly RowView[] rows;
    private readonly TMP_Text headerBadge;
    private readonly TMP_Text footerText;
    private readonly List<Texture2D> proceduralTextures = new();
    private readonly List<Sprite> proceduralSprites = new();

    private RectTransform overswingTick;
    private bool expanded = true;
    private float blinkPhase;

    internal bool Alive => root;
    internal bool Expanded => expanded;

    private sealed class RowView
    {
        internal Stat Stat;
        internal Image IconImage;
        internal RectTransform CurrentRect;
        internal RectTransform DeltaRect;
        internal RectTransform CompareRect;
        internal Image DeltaImage;
        internal Image CompareImage;
        internal TMP_Text ValueText;
        internal Color CompareBaseColor;
        internal bool Comparing;
    }

    internal Panel(EditBuildScreen editor)
    {
        var native = editor._characteristics;
        var template = native ? native._charPanelTemplate : null;
        if (!template && native)
        {
            template = native._charWeight;
        }

        // Prefer an instantiated bar: EFT may have already applied a locale-specific
        // style to it. Use its prefab if the native panel is collapsed or not built yet.
        var row = native && native._charPanelContainer
            ? native._charPanelContainer.GetComponentInChildren<CharacteristicPanel>() : null;
        if (!row) row = template;
        nameSample = row ? row.NameText : null;
        if (!nameSample || !nameSample.font)
            nameSample = editor.GetComponentInChildren<TextMeshProUGUI>(true);
        valueSample = row ? row.ValueText : null;
        infoSample = native && native._infoButtonPanel
            ? native._infoButtonPanel.GetComponentInChildren<TextMeshProUGUI>(true) : null;

        // Dynamic TMP fallback fonts need not have every Chinese glyph cached yet.
        zh = Language.Chinese;
        showAnimRows = StatsModule.Configured.EnableAnimSpeed;

        // Extract authentic Tarkov sprites and colors from the live CharacteristicPanel template.
        borderSprite = template && template.Border ? template.Border.sprite : null;
        currentSprite = template && template.Current ? template.Current.sprite : null;
        addSprite = template ? template.AddSprite : null;
        subSprite = template ? template.SubSprite : null;
        if (subSprite)
        {
            subSpriteType = template.Delta ? template.Delta.type : Image.Type.Simple;
        }
        else
        {
            subSprite = CreateDiagonalStripeSprite();
            subSpriteType = Image.Type.Tiled;
        }

        currentColor = template && template.CurrentColor.a > 0.05f ? template.CurrentColor : Rgb(0x5c6269);
        addColor = template && template.AddColor.a > 0.05f ? template.AddColor : Rgb(0x367a93);
        subColor = template && template.SubColor.a > 0.05f ? template.SubColor : Rgb(0x8e2424);

        CollectNativeIcons(native);

        var activeStats = BuildStatList();
        int totalHeight = Padding * 2 + HeaderHeight + RowGap
            + activeStats.Length * (RowHeight + RowGap)
            + FooterHeight;

        // Anchor top-right so we never collide with the top-left preset buttons or bottom-left native panel.
        var rootRect = MakeRect(editor.transform, "EG / InternalsRoot", Width, totalHeight);
        rootRect.anchorMin = rootRect.anchorMax = rootRect.pivot = new Vector2(1, 1);
        rootRect.anchoredPosition = new Vector2(-24, -96);
        root = rootRect.gameObject;
        root.SetActive(false);

        try
        {
            var host = editor.transform.TryCast<RectTransform>();
            if (host && host.rect.height > 0)
            {
                rootRect.localScale = Vector3.one * Math.Clamp(host.rect.height / 1080f, 0.75f, 1f);
            }

            // Expanded panel and collapsed tab share one drag root.
            var expRect = StretchRect(root.transform, "Expanded");
            expandedRoot = expRect.gameObject;
            AddSolid(expandedRoot, PanelBg, raycast: true);
            AttachDragger(expandedRoot, rootRect);

            int y = Padding;
            headerBadge = BuildHeader(expandedRoot.transform, y);
            y += HeaderHeight + RowGap;

            rows = new RowView[activeStats.Length];
            for (int i = 0; i < activeStats.Length; i++)
            {
                rows[i] = BuildRow(expandedRoot.transform, activeStats[i], y);
                y += RowHeight + RowGap;
            }

            footerText = BuildFooter(expandedRoot.transform, y);

            // Collapsed INFO tab.
            collapsedRoot = BuildCollapsedTab(root.transform, rootRect);

            SetExpanded(true);

            if (StatsModule.Configured.Diagnostics)
            {
                Plugin.Logger.LogInfo(
                    $"[EG:panel] native-style UI created (tpl={template != null}, subSprite={subSprite != null}, icons={icons.Count})");
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private Stat[] BuildStatList()
    {
        var list = new List<Stat>
        {
            Stat.ErgonomicWeight,
            Stat.RecolDispersion,
            Stat.RecoilCategoryMultiplierHandRotation,
            Stat.RecoilDampingHandRotation,
            Stat.RecoilReturnSpeedHandRotation,
            Stat.RecoilReturnPathDampingHandRotation,
            Stat.RecoilCamera
        };
        if (StatsModule.Configured.EnableStableIndexShot)
        {
            list.Add(Stat.RecoilStableIndexShot);
        }
        if (showAnimRows)
        {
            list.Add(Stat.AimingSpeed);
            list.Add(Stat.DrawSpeed);
        }
        return list.ToArray();
    }

    internal void ToggleExpanded() => SetExpanded(!expanded);

    internal void SetExpanded(bool value)
    {
        expanded = value;
        if (expandedRoot)
        {
            expandedRoot.SetActive(expanded);
        }

        if (collapsedRoot)
        {
            collapsedRoot.SetActive(!expanded);
        }
    }

    internal void Show(bool show)
    {
        if (root && root.activeSelf != show)
        {
            root.SetActive(show);
        }
    }

    public void Dispose()
    {
        if (root)
        {
            root.SetActive(false);
            Object.Destroy(root);
        }

        foreach (var sprite in proceduralSprites)
        {
            if (sprite)
            {
                Object.Destroy(sprite);
            }
        }

        foreach (var texture in proceduralTextures)
        {
            if (texture)
            {
                Object.Destroy(texture);
            }
        }

        proceduralSprites.Clear();
        proceduralTextures.Clear();
    }
}
