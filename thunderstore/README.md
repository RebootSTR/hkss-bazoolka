# Bazoolka (Rosary Cannon)

*English below*

Начните новую игру с **бусинной пушкой** в красном слоте знака Охотника. Удерживайте атаку, чтобы вести огонь на земле и в воздухе. Снимите пушку или смените знак на тот, где её нет, чтобы снова бить иглой.

**Hollow Knight: Silksong · Steam 1.1.33404 · Windows x64.** Перед установкой сделайте копию сохранений и выберите свободный слот. Профили модов используют общие сохранения.

## Установка

1. Закройте игру. Если раньше копировали `Bazoolka.dll` вручную, уберите эту копию из папки плагинов.
2. Установите Bazoolka через Thunderstore Mod Manager или r2modman вместе с [BepInExPack Silksong](https://thunderstore.io/c/hollow-knight-silksong/p/silksong_modding/BepInExPack_Silksong/). Запустите игру с модами.
3. В новой игре пушка уже экипирована. В старом сохранении получите её обычным способом и поставьте в красный слот активного знака.

Если скачали ZIP из [GitHub Releases](https://github.com/RebootSTR/hkss-bazoolka/releases), установите BepInExPack Silksong отдельно. В менеджере выберите **Settings → Import local mod** и укажите архив с окончанием `-Thunderstore.zip`.

При ручной установке сначала установите BepInExPack Silksong 1.0.3, затем скопируйте папку `BepInEx` из ZIP в профиль. В `BepInEx/LogOutput.log` проверьте строку `Bazoolka ready`.

## Управление

| Действие | Как выполнить |
|---|---|
| Стрельба | Удерживайте **атаку** до конца раскрутки. Отпустите, чтобы остановить очередь. Кнопка красного слота пушку не запускает. |
| Пустой магазин | Удерживайте атаку, чтобы достать пустую пушку или оставить её в руках после последней бусины. На земле и в воздухе персонаж разворачивается на месте со штатной анимацией. У края сначала отпустите направление, затем атаку. |
| Прицел | Двигайте мышь или отклоняйте стик движения. Дуга прицела 270°, до 45° ниже горизонта с каждой стороны. Во время очереди ходьба блокируется, отдача сохраняется. |
| Направление выстрела | Светлая нить видна при любом способе управления и бледнеет во время стрельбы. Чем сильнее отклонён стик, тем дальше нить от дула. Отпустите стик, чтобы вернуть нить ближе и сохранить угол до конца очереди. |
| Клавиатура | Нажмите ↑ для стрельбы вверх или два направления для диагонали. Если активна мышь, прицел следует за курсором. |
| Удар вниз | В воздухе удерживайте ↓ и **заново нажмите атаку**. Штатный удар знака работает и при пустом магазине. |
| Стрельба по нижней диагонали в воздухе | Начните очередь без ↓, затем добавьте ↓ вместе с ← или →, продолжая удерживать атаку. |
| Перезарядка | Нажмите **↑ + лечение** и дождитесь конца анимации. Для обычного лечения нажмите кнопку лечения без ↑. |

Перезарядка пушки бесплатна. У Архитектора та же команда может пополнить другие инструменты за обычную цену. Попадания дают шёлк с интервалом атаки знака. Выпущенные бусины в кошелёк не возвращаются.

## Магазин и настройки

По умолчанию в магазине **20 → 35 → 50 → 65 → 80** бусин. Каждое улучшение сумки полностью заряжает полученную пушку, даже если она снята.

После первого запуска закройте игру и откройте в профиле `BepInEx/config/hkss.bazoolka.cfg`. Изменения применятся при следующем запуске.

- `[Controls]` · `MouseAim = false` отключает прицел мышью.
- `[Magazine]` · `Capacity0`–`Capacity4` задают полную вместимость на каждом уровне сумки. Используйте положительные целые числа в неубывающем порядке.
- `[Magazine]` · `RefillOnUpgrade = false` сохраняет остаток при улучшении сумки.
- `[Debug]` · `Trace = true` включает подробный журнал для разбора ошибок.

Назначения клавиш и кнопок мыши меняются в меню клавиатуры. Мод хранит их в `BepInEx/config/hkss.bazoolka.keyboard.json` для всех слотов профиля. При запуске без мода игра загружает свою раскладку.

## Сохранения и ограничения

- **При загрузке исчезнет заряд сверх установленного лимита.** Если при лимите 20 в магазине было 63 бусины, останется 20. Кошелёк не изменится.
- В новой игре с модом 1% прохождения за пушку привязан к разрушению станка. После отключения пушка останется в сохранении, и игра может зачесть процент раньше. Для полного отката восстановите резервную копию.
- Проходимость всех участков обучения и взаимодействие со всеми рычагами ещё не проверены. Если объект не реагирует на выстрелы, попробуйте снять пушку и ударить иглой.

---

## English

Tired of chasing flying bugs with your needle? Bazoolka turns the **Rosary Cannon** into a full-fledged primary weapon with 270° aiming. Track them with your mouse or analog stick and blast them out of the air.

Start a new game with the cannon equipped in the Hunter Crest. Hold Attack to fire on the ground or in midair. Unequip the cannon or switch to a crest without it to use the Needle again.

**Hollow Knight: Silksong · Steam 1.1.33404 · Windows x64.** Back up your saves and use an empty slot. Mod profiles share the same saves.

### Installation

1. Close the game. If you previously installed `Bazoolka.dll` by hand, move that copy out of the plugins folder.
2. Install Bazoolka with Thunderstore Mod Manager or r2modman, including [BepInExPack Silksong](https://thunderstore.io/c/hollow-knight-silksong/p/silksong_modding/BepInExPack_Silksong/). Launch the game with mods.
3. A new game starts with the cannon equipped. On an existing save, unlock it normally and equip it in a red slot on your active crest.

If you downloaded the ZIP from [GitHub Releases](https://github.com/RebootSTR/hkss-bazoolka/releases), install BepInExPack Silksong separately. In the manager, choose **Settings → Import local mod** and select the file ending in `-Thunderstore.zip`.

For manual installation, install BepInExPack Silksong 1.0.3 first, then merge the ZIP's `BepInEx` folder into your profile. Look for `Bazoolka ready` in `BepInEx/LogOutput.log`.

### Controls

| Action | How to play |
|---|---|
| Fire | Hold **Attack** through the wind-up. Release to stop. The cannon's tool button is disabled. |
| Empty magazine | Hold Attack to draw the empty cannon or keep it raised after the last bead. You can turn in place with the original ground and midair animations. Near a ledge, release the movement key or center the stick before releasing Attack. |
| Aim | Use the mouse or movement stick. The 270° arc reaches 45° below horizontal on either side. You can't walk while firing, but recoil still moves you. |
| Aim guide | The thread shows your aim with any input device and dims as you fire. Tilt the movement stick farther to move the thread away from the muzzle. Release it to bring the thread back and keep your aim for the rest of the burst. |
| Keyboard | Hold ↑ to aim straight up or combine two directions to aim diagonally. An active mouse takes priority. |
| Downstrike | In midair, hold ↓ and **press Attack again**. Your crest's usual downstrike works even with an empty magazine. |
| Aim diagonally down in midair | Start firing without holding ↓. Keep Attack held and add ↓ together with ← or →. |
| Reload | Press **↑ + Bind** and let the animation finish. Press Bind without ↑ to heal normally. |

Reloading the cannon is free. With the Architect Crest, the same input can also craft other tools at their usual cost. Hits grant Silk at your crest's attack rate. Fired beads don't return to your wallet.

### Magazine and settings

The default capacity is **20 → 35 → 50 → 65 → 80** beads. Each Tool Pouch upgrade refills the cannon if you own it, even when unequipped.

After the first launch, close the game and edit `BepInEx/config/hkss.bazoolka.cfg` in your profile. Restart to apply changes.

- `[Controls]` · Set `MouseAim = false` to disable mouse aiming.
- `[Magazine]` · `Capacity0` through `Capacity4` set the total capacity at each pouch level. Use positive whole numbers. Each value should be at least as high as the previous one.
- `[Magazine]` · Set `RefillOnUpgrade = false` to keep your current ammo count on upgrade.
- `[Debug]` · Set `Trace = true` for a detailed troubleshooting log.

Remap keys and mouse buttons in the keyboard settings menu. Bazoolka stores them in `BepInEx/config/hkss.bazoolka.keyboard.json` across all save slots in the profile. Launching without the mod restores the game's own bindings.

### Saves and limitations

- **Loading a save discards ammo above the configured limit.** With a limit of 20, a magazine with 63 beads drops to 20. Your wallet is unaffected.
- On a new modded save, the cannon's 1% completion credit is tied to breaking its machine. Disabling the mod leaves the cannon in your save and may grant that credit early. Restore your backup for a full rollback.
- Some tutorial sections and lever interactions still need testing. If an object ignores shots, try unequipping the cannon and using the Needle.
