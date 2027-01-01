# C-Clamp Grip 2.0.0 – SPT 5.0.1

- Version update only. Gameplay and configuration remain identical to 1.2.1.

# C-Clamp Grip 1.2.1 – SPT 5.0.1

- Read the left Common grip directly from the installed Windows handguard bundle. This fixes the standard grip appearing after the prefab failed to load.
- Keep the selected pose while aiming by default. Turn off Keep pose while aiming to use the previous per-sight rules.
- Test the actual pose reader and compare its output with UnityPy.

# C-Clamp Grip 1.2.0 – SPT 5.0.1

- Ported the client plugin to BepInEx IL2CPP and .NET 10.
- Added the Zhukov-U FDE left-hand pose from the installed game, a three-way F7 cycle and per-slot F12 selection.
- Added separate position, blend and curl settings for each custom pose and retained legacy C-Clamp selections.

# C-Clamp Grip 1.1.0

## Changes since 1.0.0

- Added **Grip Width** to each occupied weapon slot in F12. Negative values narrow the grip and positive values widen it. The slider adjusts finger curl without moving the wrist. Leave it at **0** to keep the 1.0.0 pose.
- Grip Width works with or without a foregrip and can be adjusted independently of **Grip Blend**. The setting is saved per build and follows the weapon when you move it between slots.
- Fixed an issue where **Slot 2** could disappear in BetterBepInEx. If you change equipment while F12 is closed, the slot list now refreshes the next time you open it.
- You can now edit occupied slots in the main menu once your profile loads after a raid.

## Updating from 1.0.0

Close the game and extract the plugin ZIP into your SPT folder. Replace the existing DLL and keep your configuration and build profiles. No reset is required.


