using System;
using EFT.InventoryLogic;
using EFT.UI;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EnhancedGunsmith;

internal sealed partial class Panel
{
    private TMP_Text BuildHeader(Transform parent, int y)
    {
        var bar = TopRect(parent, "Header", Padding, y, Width - Padding * 2, HeaderHeight);
        AddSolid(bar.gameObject, Rgb(0x141715, 0.96f), raycast: false);

        MakeLabel(
            bar,
            "Title",
            Pick("隐藏属性", "INTERNALS"),
            8, 0, 210, HeaderHeight,
            13, TextMain, TextAlignmentOptions.MidlineLeft, nameSample);

        var badge = MakeLabel(
            bar,
            "Badge",
            "",
            Width - 152, 0, 108, HeaderHeight,
            12, TextMuted, TextAlignmentOptions.MidlineRight);

        // Collapse tab on the right of the header matching Image 2's handle.
        var btnRect = TopRect(bar, "CollapseBtn", Width - Padding * 2 - 24, 1, 23, HeaderHeight - 2);
        var btnImg = AddSolid(btnRect.gameObject, TabHandle, raycast: true);
        var btn = btnRect.gameObject.AddComponent<Button>();
        btn.targetGraphic = btnImg;
        btn.onClick.AddListener((Action)ToggleExpanded);
        MakeLabel(btnRect, "Arrow", "►", 0, 0, 23, HeaderHeight - 2, 11, TabInk, TextAlignmentOptions.Center);

        return badge;
    }

    private static void AttachDragger(GameObject targetWithGraphic, RectTransform moveRoot)
    {
        // UIDragComponent natively requires a concrete Graphic (Image) on the same GameObject.
        var dragger = targetWithGraphic.AddComponent<UIDragComponent>();
        if (dragger)
        {
            dragger.Init(moveRoot, false);
        }
    }

    private GameObject BuildCollapsedTab(Transform parent, RectTransform moveRoot)
    {
        // Compact 82x54 INFO-style button matching Image 2.
        const int tabW = 82;
        const int tabH = 54;
        var rect = MakeRect(parent, "CollapsedTab", tabW, tabH);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1, 1);
        rect.anchoredPosition = Vector2.zero;

        var bg = AddSolid(rect.gameObject, TabBg, raycast: true);
        AttachDragger(rect.gameObject, moveRoot);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = bg;
        button.onClick.AddListener((Action)ToggleExpanded);

        // 6 subtle bulleted horizontal bars behind the text, echoing Image 2's INFO thumbnail.
        for (int i = 0; i < 6; i++)
        {
            int ly = 8 + i * 7;
            AddSolid(TopRect(rect, "Dot", 8, ly, 3, 3).gameObject, TabStripe, raycast: false);
            AddSolid(TopRect(rect, "Line", 14, ly + 1, 38, 1).gameObject, TabStripe, raycast: false);
        }

        MakeLabel(rect, "InfoText", "INFO+", 4, 0, 56, tabH, 16, TextMain, TextAlignmentOptions.Center, infoSample);

        // Right light-gray handle with left-pointing arrow.
        var handle = TopRect(rect, "Handle", tabW - 20, 3, 17, tabH - 6);
        AddSolid(handle.gameObject, TabHandle, raycast: false);
        MakeLabel(handle, "Arrow", "◄", 0, 0, 17, tabH - 6, 12, TabInk, TextAlignmentOptions.Center);

        return rect.gameObject;
    }

    private static RectTransform Marker(Transform track, string name, float fraction, Color color)
    {
        var tick = MakeRect(track, name, 1, 0);
        tick.anchorMin = new Vector2(fraction, 0f);
        tick.anchorMax = new Vector2(fraction, 1f);
        tick.pivot = new Vector2(0.5f, 0.5f);
        tick.anchoredPosition = Vector2.zero;
        tick.sizeDelta = new Vector2(1f, 0f);
        AddSolid(tick.gameObject, color, raycast: false);
        return tick;
    }

    private RowView BuildRow(Transform parent, Stat stat, int y)
    {
        int rowW = Width - (Padding + RowInset) * 2;
        var rowRect = TopRect(parent, "Row_" + stat, Padding + RowInset, y, rowW, RowHeight);

        var borderImg = AddSolid(rowRect.gameObject, RowBorder, raycast: false);
        if (borderSprite)
        {
            borderImg.sprite = borderSprite;
            borderImg.type = Image.Type.Sliced;
        }

        // Inner dark bar track inset 1px inside border.
        var track = InsetRect(rowRect, "Track", 1, 1, 1, 1);
        AddSolid(track.gameObject, TrackBg, raycast: false);

        // Layer 1: Current gray fill (anchors dynamically set on Render).
        var curRect = BarLayerRect(track, "Current");
        var curImg = curRect.gameObject.AddComponent<Image>();
        curImg.raycastTarget = false;
        if (currentSprite)
        {
            curImg.sprite = currentSprite;
        }

        curImg.color = currentColor;

        // Layer 2: Mod Delta fill (solid or diagonal striped).
        var deltaRect = BarLayerRect(track, "Delta");
        var deltaImg = deltaRect.gameObject.AddComponent<Image>();
        deltaImg.raycastTarget = false;
        deltaImg.color = addColor;

        // Layer 3: Hover CompareDelta fill (blinking 0.2..0.6 alpha).
        var cmpRect = BarLayerRect(track, "CompareDelta");
        var cmpImg = cmpRect.gameObject.AddComponent<Image>();
        cmpImg.raycastTarget = false;
        if (addSprite)
        {
            cmpImg.sprite = addSprite;
        }

        cmpImg.color = addColor;
        cmpRect.gameObject.SetActive(false);

        Marker(track, "CalibTick", Rules.AnchorFraction, CalibColor);
        if (stat == Stat.ErgonomicWeight)
        {
            overswingTick = Marker(track, "Overswing", 0, Rgb(0xe34840, .95f));
            overswingTick.gameObject.SetActive(false);
        }

        // Foreground icon + stat name + right-aligned numeric value.
        var iconRect = TopRect(track, "Icon", 5, (RowHeight - 2 - 16) / 2, 16, 16);
        var iconImg = iconRect.gameObject.AddComponent<Image>();
        iconImg.raycastTarget = false;
        iconImg.preserveAspect = true;
        iconImg.sprite = IconFor(stat);
        iconImg.color = Rgb(0xcfd3ce);

        // Reserve a separate numeric column even for RecoilReturnPathDampingHandRotation.
        int valueX = rowW - 156;
        MakeLabel(
            track,
            "Name",
            StatTitle(stat),
            26, 0, valueX - 30, RowHeight - 2,
            13, TextMain, TextAlignmentOptions.MidlineLeft, nameSample);

        var valueText = MakeLabel(
            track,
            "Value",
            "",
            valueX, 0, 146, RowHeight - 2,
            13, TextMain, TextAlignmentOptions.MidlineRight, valueSample);

        return new RowView
        {
            Stat = stat,
            IconImage = iconImg,
            CurrentRect = curRect,
            DeltaRect = deltaRect,
            CompareRect = cmpRect,
            DeltaImage = deltaImg,
            CompareImage = cmpImg,
            ValueText = valueText
        };
    }

    private TMP_Text BuildFooter(Transform parent, int y)
    {
        var bar = TopRect(parent, "Footer", Padding, y, Width - Padding * 2, FooterHeight);
        AddSolid(bar.gameObject, Rgb(0x0f1110, 0.94f), raycast: false);
        return MakeLabel(
            bar,
            "Status",
            "",
            6, 0, Width - Padding * 2 - 12, FooterHeight,
            11, TextMuted, TextAlignmentOptions.MidlineLeft);
    }

    private static Color Rgb(int hex, float alpha = 1f) => new(
        ((hex >> 16) & 255) / 255f,
        ((hex >> 8) & 255) / 255f,
        (hex & 255) / 255f,
        alpha);

    private static RectTransform MakeRect(Transform parent, string name, int width, int height)
    {
        var obj = new GameObject(name, new[] { Il2CppType.Of<RectTransform>() });
        obj.layer = parent.gameObject.layer;
        var rect = obj.transform.Cast<RectTransform>();
        rect.SetParent(parent, false);
        rect.sizeDelta = new Vector2(width, height);
        return rect;
    }

    private static RectTransform TopRect(Transform parent, string name, int x, int y, int width, int height)
    {
        var rect = MakeRect(parent, name, width, height);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -y);
        return rect;
    }

    private static RectTransform StretchRect(Transform parent, string name)
    {
        var rect = MakeRect(parent, name, 0, 0);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        return rect;
    }

    private static RectTransform InsetRect(Transform parent, string name, int left, int top, int right, int bottom)
    {
        var rect = StretchRect(parent, name);
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(-right, -top);
        return rect;
    }

    private static RectTransform BarLayerRect(Transform parent, string name)
    {
        var rect = MakeRect(parent, name, 0, 0);
        rect.anchorMin = new Vector2(0f, 0f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        return rect;
    }

    private static Image AddSolid(GameObject go, Color color, bool raycast)
    {
        var image = go.AddComponent<Image>();
        image.raycastTarget = raycast;
        image.color = color;
        return image;
    }

    private TMP_Text MakeLabel(
        Transform parent,
        string name,
        string value,
        int x,
        int y,
        int width,
        int height,
        int size,
        Color color,
        TextAlignmentOptions alignment,
        TMP_Text sample = null)
    {
        var text = TopRect(parent, name, x, y, width, height).gameObject.AddComponent<TextMeshProUGUI>();
        text.raycastTarget = false;
        bool matchSize = sample && sample.font;
        if (!matchSize) sample = nameSample;
        float preferred = size;
        if (sample && sample.font)
        {
            // Borrow the native TMP assets; never instantiate a material or edit the
            // native widget. Do not inherit forced upper/lowercase for field IDs.
            text.font = sample.font;
            if (sample.fontSharedMaterial) text.fontSharedMaterial = sample.fontSharedMaterial;
            text.fontStyle = sample.fontStyle & (FontStyles.Bold | FontStyles.Italic);
            text.fontWeight = sample.fontWeight;
            text.characterSpacing = sample.characterSpacing;
            text.wordSpacing = sample.wordSpacing;
            if (matchSize && sample.fontSize > 0) preferred = sample.fontSize;
        }

        text.fontSize = preferred;
        if (matchSize || name == "Name" || name == "Value")
        {
            // Shrink only when the native size would clip a long ID or comparison.
            text.fontSizeMin = Math.Min(9f, preferred);
            text.fontSizeMax = preferred;
            text.enableAutoSizing = true;
        }
        text.color = color;
        text.alignment = alignment;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Truncate;
        text.text = value;
        return text;
    }
}
