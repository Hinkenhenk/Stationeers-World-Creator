# World Creator

An in-game world editor for Stationeers. Create a world from scratch, start from a vanilla preset, or edit a world installed locally or through Steam Workshop.

## Install

Requires Stationeers, BepInEx 5 and [StationeersLaunchPad](https://stationeerslaunchpad.github.io/).

1. Download the **WorldCreator ZIP** from [Releases](https://github.com/Hinkenhenk/Stationeers-World-Creator/releases/latest).
2. Close Stationeers and extract the `WorldCreator` folder into `Documents\My Games\Stationeers\mods`.
3. Enable **StationeersWorldCreator** in your LaunchPad profile, then open **Create World** from the game's main menu.

The installed folder should contain:

```text
WorldCreator/
  About/
    About.xml
  WorldCreator.dll
  README.txt
```

## Using the editor

Choose **Create a New World** for a blank project, or **Load a World** to edit an installed world definition. Use Guided Setup to work through terrain, masks, the landing site and starting conditions one step at a time.

- **Environment:** gas composition, temperature curves and climate calculations.
- **Weather:** installed events, custom effects and a reusable weather library.
- **Orbit & seasons:** orbital settings, rotation period or speed, rotation axes, tidal locking, landing coordinates and a rotating preview.
- **Starting conditions:** add compatible items, landers or supply kits and edit their slots, stacks and tank contents. **More options** exposes colour, battery charge, consumable fill and reagents for compatible items.
- **Terrain:** preview and compile World Machine RAW-FP32 heightmaps into named terrain folders, or select compiled terrain from Asset Libraries.
- **Map Studio:** paint region masks, lay out and bake caves, and choose or paint surface materials.
- **Resources, Asset libraries and Advanced:** ore settings, project files and the underlying XML fields.
- **World files:** browse the saved mod and edit its XML. World Creator validates the edited file and reloads the project when the edit is valid.

Each page has a **Help** button. When finished, choose **Create world mod**. Load a local World Creator export to revise it with **Update world mod**; its previous version is backed up outside the mods folder. Restart Stationeers, enable the generated world mod in LaunchPad, then select it when starting a new world.

Export errors identify the affected field or item and offer a shortcut to its settings. Missing images can be replaced with a solid-colour PNG. Advanced has a live search that filters cards as you type.

A blank project needs compiled terrain before it can be played. The climate preview shows the initial world conditions; active weather, phase changes and player heat can change the result in game.

Tested with Stationeers **0.2.6429.27802**. Game assemblies are read from your installation and are not included here.

Report problems in [Issues](https://github.com/Hinkenhenk/Stationeers-World-Creator/issues), with the mod version and the relevant log or screenshot.

## Asset Creator

Create planets, moons, primary stars, and rocket travel maps. Import an original PNG in **Asset Libraries**, then select it under **Primary Star Appearance** and apply the settings. You can adjust the star's visual diameter, glow and light colour. A native sun prefab supplies the game's lighting and orbital behaviour.

**Playing a world with runtime features** requires enabling both the world mod and the [World Creator Runtime Library](https://github.com/Hinkenhenk/Stationeers-World-Creator-Runtime) in LaunchPad. Exports declare the dependency for features such as custom star visuals, skyboxes and painted terrain materials. To revert a custom star, choose **Use stock sun**, apply the appearance and update the world mod.

For a rocket map, add destinations and choose each route's parent, coordinates and difficulty. Apply it to the world. You can switch back to an installed map in **Map Studio**. Custom rocket maps use Stationeers' native map format.

## Map Studio

Paint region masks with a brush or one pixel at a time. Use the mouse wheel over the map to zoom, and hold the wheel button to pan. The pipette selects a region from its mask colour; Ctrl+Z undoes recent map changes.

Select the playable-bounds mask to draw a polygon, square or circle. Move the area, resize it, or add polygon corners, then choose **Apply area**. Region names, descriptions and RGB colours are edited in the palette; the editor keeps the XML references connected for you. Adding, renaming or deleting a region also updates its linked data in the exported world.

Open **Terrain Materials** to paint with material folders from Asset Libraries. Each folder groups colour, normal and roughness maps. **Soften edges between materials** uses Runtime Library 0.1.020 or newer.

## Code layout

The editor and world data are split by feature. To change a page, start with its `WorldCreatorWindow.<feature>.cs` file. The matching `WorldProject.<feature>.cs` file handles its XML and validation.

- `WorldCreatorWindow.Layout.cs`: page layout, navigation and the shared header/footer.
- `WorldCreatorWindow.Cards.cs`, `Controls.cs` and `Styles.cs`: card spacing, dropdowns, tooltips and appearance.
- `WorldCreatorWindow.TemperatureChart.cs`, `Climate.cs`, `Orbit.cs` and `MapStudio.cs`: previews and their controls.
- `WorldProject.cs`: project construction and shared state. `WorldProject.Types.cs` defines the data passed to the editor.
- `WorldProject.Export.cs` and `Validation.cs`: world-mod files, reference checks and safe export staging.

Each method has a summary describing its purpose. Keep control flow shallow: prefer three or four indentation levels, and review any case that needs more than five. Page drawing and model changes must preserve Unity's Layout/Repaint ordering.

## Release builds

Releases are built locally and uploaded as prebuilt packages. GitHub Actions is not used.

Update the editor version in `WorldCreator/BuildInfo.cs` and `WorldCreator/About/About.xml`, then build and test before packaging its ZIP and SHA256 checksum. [World Creator Runtime](https://github.com/Hinkenhenk/Stationeers-World-Creator-Runtime) has its own source repository and release versions. Packages contain our DLL, mod metadata, Workshop artwork and installation notes; game assemblies and extracted game assets are excluded.
