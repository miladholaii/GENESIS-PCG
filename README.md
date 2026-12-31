# Genesis PCG

**Procedural World Generation Toolkit for Unreal Engine** · 0.8.2 · Windows x64 · Editor preview

## License and permitted use

**[Genesis PCG Community License 1.0](LICENSE)** · Source available · Copyright © 2026 Milad Holaii

- **Free to use** for personal and commercial projects. Study, build and modify Genesis internally, collaborate through GitHub forks and submit contributions.
- **Sell your work** including games, animations, maps and architectural visualizations without Genesis royalties. A finished product may embed necessary compiled runtime components with the notices required by section 3.
- **Keep the original credits** and identify modifications. Do not claim Genesis as your own or rename and republish it.
- **Written permission is required** to sell or redistribute Genesis itself, modified editions or extracted code outside the license exceptions. This includes Fab and other marketplaces. Third-party terms still apply.

The [full English license](LICENSE) governs.

[راهنمای فارسی](README.fa.md) · [Build](#build-on-windows) · [First city](#first-city) · [Limitations](#limitations)

Genesis PCG helps environment artists plan a city on an Unreal Landscape. Pick a working area, inspect the slopes, draw the streets that matter and preview how the rest of the neighborhood could fit. The repository includes the **GenesisLab** Unreal project, a C++ plugin and the **Genesis Studio** desktop editor.

![Terrain analysis on a synthetic landscape in Genesis Studio](docs/images/map.png)

## What you can do

| Workflow | Tools and output |
| --- | --- |
| Inspect terrain | Capture a region of a loaded Landscape. Compare contours, slope, elevation, cross sections and a color-coded suitability overlay. |
| Shape the site | Preview leveling, smoothing, masks and cut/fill. Review changes before writing to a Landscape edit layer. |
| Plan a neighborhood | Draw a boundary, assign districts, lock hand-drawn routes and preview a seeded street network. |
| Edit roads | Adjust splines, junctions and road profiles. Choose sidewalks, curbs, drainage, medians and planting strips. |
| Place buildings | Divide blocks into parcels and use frontage or footprint patterns to create editable building massing. The [Iranian pattern library](Plugins/GenesisPCG/Studio/Modules/Patterns/IranianPatterns.json) includes building and open-space shapes. |
| Detail surfaces | Use procedural wall and paving tools, including mask-based paving variation. |

![Earthworks preview on synthetic terrain](docs/images/earthmap.png)

## Build on Windows

Use Unreal Engine 5.8.4, Visual Studio 2022 with Game development with C++, the Windows SDK and the .NET Framework 4.8 targeting pack. The source distribution excludes compiled binaries. In PowerShell, run these commands from the repository root. Adjust the engine path first.

```powershell
$UE = 'C:\Program Files\Epic Games\UE_5.8'
$Project = (Resolve-Path .\GenesisLab.uproject).Path
& .\Plugins\GenesisPCG\Studio\BuildStudio.ps1
& "$UE\Engine\Build\BatchFiles\Build.bat" GenesisLabEditor Win64 Development "-Project=$Project" -WaitMutex
& "$UE\Engine\Binaries\Win64\UnrealEditor.exe" $Project
```

The first command that builds Studio writes `GenesisStudio.exe` beside its script. If **Open Genesis** cannot launch Studio, check that file first. Rebuild Studio after changing C# or XAML. Rebuild GenesisLabEditor after changing the C++ plugin.

## First city

1. Create and save a level with a Landscape. Enable edit layers for terrain changes. Load the region you intend to edit.
2. In **Tools → Genesis PCG → Terrain Selection**, refresh the map, drag a small rectangle, then choose **Capture Area** and **Open Genesis**.
3. Inspect **Slope** and **Suitability**. Start on gentle terrain. If you change the terrain, check the preview before applying it to Unreal.
4. In **City Planning**, close a city boundary. Draw and lock a main road if you want it preserved, then use **Complete** to propose the surrounding network. Inspect the preview before committing changes.
5. Check the result in Unreal and save the level. Keep a copy before grading a real production map.

## Limitations

- This is an editor workflow. Studio relies on the Unreal connection for capture and world updates. It is not a packaged game or a standalone city simulator.
- The capture grid is sampled at up to 513 points per axis. On large worlds, work in smaller loaded regions. Grading is limited to 4 million loaded vertices and up to 25 m of cut or fill. A preview may miss fine terrain details.
- Preview history and Unreal edits are separate. Reapply a restored preview to update the Landscape. Recapturing starts a new terrain history.
- Buildings are conceptual volumes. The patterns do not supply finished interiors, construction drawings or structural calculations. Suitability and road grades are design aids. Review tight junctions and steep sites manually.
- No private levels, production assets, pretrained models or third-party plugin binaries are included.

## Optional integrations

- **Gaea** exchanges terrain through heightmap files. Its tools and license are separate.
- **Houdini Engine** is optional and disabled in the sample project. For that workflow install a compatible SideFX plugin, enable it in the project and use a licensed Houdini environment to build the layout asset from [the supplied scripts](Plugins/GenesisPCG/Houdini). The compiled asset is excluded.
- **Local advice** can use LM Studio on localhost port 1234. The basic editor workflow does not require a model.

## Development

[GenesisEditor](Plugins/GenesisPCG/Source/GenesisEditor) handles the Unreal panel, capture, grading and synchronization. [GenesisRuntime](Plugins/GenesisPCG/Source/GenesisRuntime) contains the feature actors and procedural geometry. [Studio modules](Plugins/GenesisPCG/Studio/Modules) contain the planning, history and visualization logic.

Run `& .\Plugins\GenesisPCG\Studio\BuildStudio.ps1 -Verify` to **compile** the [test harness](Tests). This does not run the suite. Some tests use local fixture maps omitted here. For a focused editor check, run `Automation RunTests Genesis.Terrain.PanelTabs` in the Unreal console.

When reporting an issue, include the engine version, capture dimensions, seed, steps and a screenshot. Remove private map data and credentials before posting.
