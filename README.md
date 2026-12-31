# Enhanced Gunsmith · 枪匠系统拓展

**SPT 5.0 · EFT 48982 · v1.0.0**

[中文](#中文) · [English](#english) · [下载安装包 / Download ZIP](https://github.com/Wlikinson/EnhancedGunsmith/releases/download/v1.0.0/EnhancedGunsmith-1.0.0-SPT5.zip) · [所有发布文件 / Release files](https://github.com/Wlikinson/EnhancedGunsmith/releases/tag/v1.0.0)

## 中文

这个模组主要实现了通过配件系统对枪械隐藏属性的编辑、通过生成一个在内存中的暂存预设允许玩家去靶场直接试枪、以及预设编辑界面背景的替换和3d场景挂载。下面详细介绍每个功能。

属性面板、操作提示和 F12 菜单跟随游戏语言。中文客户端保留中文名称，其他语言使用英文，隐藏属性直接显示字段 ID。切换游戏语言后，重新打开 F12 即可刷新菜单，原设置不变。

### 1、隐藏属性编辑
（1）这个模组将以下的枪械模板字段加入了可被配件调整数值的范畴：

1. RecolDispersion

2. RecoilCategoryMultiplierHandRotation

3. RecoilCamera

4. RecoilDampingHandRotation

5. RecoilReturnPathDampingHandRotation

6. RecoilReturnSpeedHandRotation

除此之外，本模组会通过直接操作通过计算方法得到的、用于判断过摆和开镜速度的真实人机来体现一部分机制。如果枪械上装有能影响开镜动画、切枪动画速度的配件则不保证和动作替换类模组的兼容性。

（2）这个模组的所有配置都是局部、本地的，不会也不应当会对你的存档进行任何修改。如果你需要卸载这个模组，直接将其从你的xxx/BepInEx下移除即可。

（3）这个模组的数值累加计算采用了软上限边界，遵循如下的公式：

$$
f(x)=
\begin{cases}
x, & 0 \le x \le a \\
a + \dfrac{(b-a)(x-a)}{(b-a)+(x-a)}, & x > a
\end{cases}
$$

其中a,b可以在attachments.json:8-9里自行调整数值，配件附带的隐藏属性也可以在同文件内自行调整。从a开始触发数值惩罚，趋近于b。

### 2、试枪系统

在F12菜单里设置好 暂存预设 键后，到预设界面对着任何完整预设按下热键即可完成暂存。本质上是在内存中保存了一个预设，不完整的预设会在试枪时被拒绝取出。

到靶场按下同一个热键之后会直接取出暂存预设对应的枪械，会自动向供弹具内填满枪械对应的默认弹药种类，如果在仓库内有对应的枪械的话会使用该枪已经安装的供弹具上的弹药。

无需购买，随心所欲。妈妈再也不用担心我不知道改出来的枪啥样了。

### 3、预设背景替换

这个模组允许你将原版的主菜单界面scene旋转180°替换为你藏身处工作台的一整个3d场景，并且按照藏身处的照明等级设置了环境光源。你可以在F12菜单里配置以下场景选项：

1. 工作台等级

2. 照明系统等级

3. 桌面台灯亮度

4. 环境光照亮度

当然，你也可以随时切换到原版的预设界面和一个用于回退的，名叫bay06的低模占位符背景。

3d场景界面的操作非常简单——按住左键拖动改变枪械姿态，按住右键拖动改变视角，滚轮滑动控制摄像机距离。理论上不和任意改变枪械预设背景和预设渲染摄像机的mod冲突，但是优先级无法由本模组控制。本人不对任何这类冲突负责。

### 安装方法

1. 下载并解压。

2. 双击打开解压出的文件夹，单击选择bepinex文件夹。

3. 复制。（任何手段）

4. 打开你的SPT根目录。就是装着escapefromtarkov.exe的那个文件夹。

5. 粘贴。

这都看不懂的话让大肥鱼帮你装。

### 卸载方法

1. 找到你SPT根目录下的bepinex文件夹。

2. 只删除 `BepInEx/plugins/EnhancedGunsmith` 这个文件夹。

卸载完成。

---

## English

This mod lets attachments change hidden weapon stats, stores a temporary copy of your build in memory so you can try it at the Shooting Range, and brings your Hideout Workbench into the preset editor as a full 3D scene. Here's how each feature works.

If your game is set to any language other than Chinese, the stats panel, notifications and F12 menu appear in English. The panel uses the original field IDs as stat names. Reopen F12 after switching languages. Your settings stay the same.

### 1. Hidden weapon stats

Attachments can now modify the following six weapon template fields:

1. `RecolDispersion`
2. `RecoilCategoryMultiplierHandRotation`
3. `RecoilCamera`
4. `RecoilDampingHandRotation`
5. `RecoilReturnPathDampingHandRotation`
6. `RecoilReturnSpeedHandRotation`

The mod also adjusts the calculated ergonomic weight that the game uses to determine aim overshoot and how quickly you aim down sights (ADS). If an attachment changes ADS or weapon-switching speed, I can't guarantee compatibility with mods that replace those animations.

All settings are local to your game. The mod doesn't write to your save. To uninstall it, just remove the mod's folder from `BepInEx/plugins`.

#### How the soft cap works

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

### 2. Try a build at the Shooting Range

Open **F12 → Enhanced Gunsmith → Hotkeys** and bind **02 Store Preset**. Open a complete build in the preset editor and press that hotkey to store a copy in memory. You can store an unfinished build, but the range won't let you test it until all essential parts are in place.

Head to the Shooting Range in your Hideout and press the **same hotkey** to draw a test copy of the weapon. The mod fills the magazine with the weapon's default ammunition. If you started with a weapon from your stash, the test copy keeps any compatible rounds already in its magazine and tops it off with the default ammo.

No shopping required. Try whatever you like. Relax, Mom — I can finally find out how my build handles before I buy it!

### 3. Preset editor backgrounds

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

### Installation

1. Download and extract the archive.
2. Open the extracted folder and select the `BepInEx` folder.
3. Copy it. Any way you like.
4. Open your SPT root folder. That's the one with `EscapeFromTarkov.exe`. On SPT 5.0, the server and launcher are inside `SPT_Runtime`. If you can't find all three, you're in the wrong place.
5. Paste `BepInEx` into the root folder, **not** into `SPT_Runtime`. Merge folders if prompted.

Still stuck? Ask any agent to install it for you.

### Uninstallation

1. Open `BepInEx/plugins` in your SPT root folder.
2. Delete the `EnhancedGunsmith` folder.

That's it. You're done.
