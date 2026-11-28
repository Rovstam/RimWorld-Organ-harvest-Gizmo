# Organ harvest Gizmo

## What this mod does

- `Patches\OrganHarvestGizmo.xml` adds `CompProperties_OrganHarvestGizmo` to pawns and registers `Designator_OrganHarvest` in the Orders category.
- `Source\CompOrganHarvestGizmo.cs` implements the prisoner-only gizmo and the map designator.
- The gizmo's right-click menu queues vanilla medical bills for eligible organ removals and installing a simple prosthetic heart. It also lets users suspend or cancel the queued harvest bills.
- The Orders designator applies the full-harvest and no-liver actions to selected or all colony prisoners.
- A simple prosthetic heart is not eligible for the "Harvest heart" menu option.

## Build

- The mod targets RimWorld 1.7 with a `net10.0` C# project at `Source\OrganHarvestGizmo.csproj`.
- Build from the mod root with `dotnet build .\Source\OrganHarvestGizmo.csproj`. Set the MSBuild property `RimWorldDir` if the game installation is not at the project's default path.
- The project writes the mod assembly to `Assemblies\OrganHarvestGizmo.dll`.
