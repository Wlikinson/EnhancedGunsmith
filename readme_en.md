# Enhanced Gunsmith — Gunsmithing Expanded

This mod lets attachments change hidden weapon stats, stores a temporary copy of your build in memory so you can try it at the Shooting Range, and brings your Hideout Workbench into the preset editor as a full 3D scene. Here's how each feature works.

If your game is set to any language other than Chinese, the stats panel, notifications and F12 menu appear in English. The panel uses the original field IDs as stat names. Reopen F12 after switching languages. Your settings stay the same.

## 1. Hidden weapon stats

Attachments can now modify the following six weapon template fields:

1. `RecolDispersion`
2. `RecoilCategoryMultiplierHandRotation`
3. `RecoilCamera`
4. `RecoilDampingHandRotation`
5. `RecoilReturnPathDampingHandRotation`
6. `RecoilReturnSpeedHandRotation`

The mod also adjusts the calculated ergonomic weight that the game uses to determine aim overshoot and how quickly you aim down sights (ADS). If an attachment changes ADS or weapon-switching speed, I can't guarantee compatibility with mods that replace those animations.

All settings are local to your game. The mod doesn't write to your save. To uninstall it, just remove the mod's folder from `BepInEx/plugins`.

### How the soft cap works

The mod adds up the effects of all your attachments before applying a soft cap to the net change in each stat:

$$
f(x)=
\begin{cases}
x, & 0 \le x \le a \\
a + \dfrac{(b-a)(x-a)}{(b-a)+(x-a)}, & x > a
\end{cases}
$$

Here, $x$ is the size of the change relative to the original stat. You get the full effect up to $a$. Beyond that, each additional bonus gives you a little less, and the total effect approaches $b$.

To change $a$ and $b$, open `BepInEx/plugins/EnhancedGunsmith/attachments.json` and look under `SoftCap` (lines 8–9 in the included file). `Start` sets $a$ and `Max` sets $b$. You can edit each attachment's hidden stat modifiers in the same file.

## 2. Try a build at the Shooting Range

Open **F12 → Enhanced Gunsmith → Hotkeys** and bind **02 Store Preset**. Open a complete build in the preset editor and press that hotkey to store a copy in memory. You can store an unfinished build, but the range won't let you test it until all essential parts are in place.

Head to the Shooting Range in your Hideout and press the **same hotkey** to draw a test copy of the weapon. The mod fills the magazine with the weapon's default ammunition. If you started with a weapon from your stash, the test copy keeps any compatible rounds already in its magazine and tops it off with the default ammo.

No shopping required. Try whatever you like. Relax, Mom — I can finally find out how my build handles before I buy it!

## 3. Preset editor backgrounds

The vanilla preset editor uses the main menu scene rotated 180°. This mod lets you swap it for a full 3D recreation of your Hideout Workbench, with ambient lighting that matches your Hideout's Illumination level.

The **F12** menu lets you adjust four scene settings:

1. Workbench level
2. Illumination level
3. Desk lamp brightness
4. Ambient light brightness

You can always switch back to the vanilla background or use **Bay 06**, a low-poly fallback scene.

To look around the 3D scene:

- **Left-click and drag** to rotate the weapon.
- **Right-click and drag** to orbit the camera around it.
- **Scroll** to move the camera closer or farther away.

In theory, this should work alongside other mods that change the preset editor's background or preview camera. This mod can't control which one takes priority, though, and I can't take responsibility for conflicts between them.

## Installation

1. Download and extract the archive.
2. Open the extracted folder and select the `BepInEx` folder.
3. Copy it. Any way you like.
4. Open your SPT root folder. That's the one with `EscapeFromTarkov.exe`. On SPT 5.0, the server and launcher are inside `SPT_Runtime`. If you can't find all three, you're in the wrong place.
5. Paste `BepInEx` into the root folder, **not** into `SPT_Runtime`. Merge folders if prompted.

Still stuck? Ask any agent to install it for you.

## Uninstallation

1. Open `BepInEx/plugins` in your SPT root folder.
2. Delete the `EnhancedGunsmith` folder.

That's it. You're done.
