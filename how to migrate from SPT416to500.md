# Migrating an SPT 4.1.6 mod to SPT 5.0

This document describes the migration of HudBreakout from SPT 4.1.6 to SPT 5.0. The important change is that this is not just a version or reference-path update: the SPT 5.0 installation used for this migration runs Tarkov through IL2CPP and BepInEx on .NET 10, while the old project targeted .NET Framework 4.7.2 and referenced the Mono-managed game assemblies.

The examples use the installation path `F:\SPT-5.0-BE`. Change it to match your own SPT 5.0 directory.

## 1. Identify the target installation

Before editing the project, inspect the SPT 5.0 directory and establish:

- Which scripting backend is in use (Mono or IL2CPP).
- Which .NET runtime and BepInEx version the launcher reports.
- Where the game's interop assemblies and BepInEx assemblies are located.
- Which Unity and game assemblies the mod actually uses.

For the SPT 5.0 installation used for HudBreakout, the relevant layout was:

```text
F:\SPT-5.0-BE\
  BepInEx\
    core\
      0Harmony.dll
      BepInEx.Core.dll
      BepInEx.Unity.Common.dll
      BepInEx.Unity.IL2CPP.dll
      Il2CppInterop.Runtime.dll
    interop\
      Assembly-CSharp.dll
      Il2Cppmscorlib.dll
      PlayerEnums.dll
      UnityEngine.*.dll
      Unity.TextMeshPro.dll
```

There was no `EscapeFromTarkov_Data\Managed` directory. The BepInEx log reported the IL2CPP backend and .NET 10 runtime. Use the actual files and logs from your own install rather than assuming every SPT 5.0 distribution has exactly the same layout.

## 2. Update the project target and reference paths

The old HudBreakout projects targeted `net472` and resolved game assemblies from:

```text
$(SptPath)\EscapeFromTarkov_Data\Managed
```

For the target installation, both the main mod and optional Fika companion now target `net10.0`. Game and Unity interop references come from `BepInEx\interop`; loader, IL2CPP, and Harmony references come from `BepInEx\core`.

The main project properties now follow this pattern:

```xml
<TargetFramework>net10.0</TargetFramework>
<SptPath Condition="'$(SptPath)' == ''">F:\SPT-5.0-BE</SptPath>
<Interop>$(SptPath)\BepInEx\interop</Interop>
<BepInExCore>$(SptPath)\BepInEx\core</BepInExCore>
```

For example, the game and loader references use the new directories:

```xml
<Reference Include="Assembly-CSharp">
  <HintPath>$(Interop)\Assembly-CSharp.dll</HintPath>
  <Private>false</Private>
</Reference>
<Reference Include="BepInEx.Unity.IL2CPP">
  <HintPath>$(BepInExCore)\BepInEx.Unity.IL2CPP.dll</HintPath>
  <Private>false</Private>
</Reference>
<Reference Include="Il2CppInterop.Runtime">
  <HintPath>$(BepInExCore)\Il2CppInterop.Runtime.dll</HintPath>
  <Private>false</Private>
</Reference>
```

Keep game, Unity, Harmony, and BepInEx references non-copy-local (`Private=false`). They are supplied by the game/loader and should not be bundled as mod dependencies.

HudBreakout also added references to `Il2Cppmscorlib.dll` and `PlayerEnums.dll` from `interop`. The first is needed for IL2CPP object types; the second contains `EBodyPart` in this game build. Compiler diagnostics are useful for identifying such types that have moved to another interop assembly.

The projects validate that the expected SPT 5.0 interop and IL2CPP loader assemblies exist. If the game is installed elsewhere, pass its directory as an MSBuild property:

```powershell
dotnet build HudBreakout.csproj -c Release -p:SptPath=E:\Games\SPT
```

Apply the same `SptPath` value to the companion project when building it directly.

## 3. Migrate the plugin entry point and Unity components

The old plugin inherited from `BaseUnityPlugin`, and its `Awake`/`Update` methods ran on the plugin component. For this IL2CPP setup, HudBreakout now inherits from `BepInEx.Unity.IL2CPP.BasePlugin` and initializes in `Load()`.

Ordinary managed C# `MonoBehaviour` classes cannot simply be added to an IL2CPP `GameObject`. Register each custom component with Il2CppInterop before adding it:

```csharp
ClassInjector.RegisterTypeInIl2Cpp<HudBreakoutRuntime>();
ClassInjector.RegisterTypeInIl2Cpp<HudRoot>();
ClassInjector.RegisterTypeInIl2Cpp<HitAudioPlayer>();
```

An IL2CPP component needs an `IntPtr` constructor that forwards to the base class:

```csharp
internal sealed class HudBreakoutRuntime : MonoBehaviour
{
    public HudBreakoutRuntime(IntPtr ptr) : base(ptr) { }
}
```

HudBreakout moved the former plugin `Awake`/`Update`/`OnDestroy` responsibilities into the registered `HudBreakoutRuntime` component. That component creates the HUD, owns the Harmony instance, checks whether the HUD needs to be recreated, and cleans up when destroyed. The UI root and audio player are also registered components.

The IL2CPP `BasePlugin` API does not expose the old `BaseUnityPlugin.Info` property in the same way, so HudBreakout finds its assets directory from the loaded assembly:

```csharp
var pluginDirectory = Path.GetDirectoryName(
    typeof(HudBreakoutPlugin).Assembly.Location);
```

Logging uses the `BasePlugin` log source saved during `Load()`, which other mod classes access through `HudBreakoutPlugin.LogSource`.

## 4. Adapt Unity and BepInEx APIs to interop types

IL2CPP interop assemblies expose generated signatures that can differ from their familiar Mono equivalents. HudBreakout needed these adjustments:

- **Configuration shortcuts:** `KeyboardShortcut` is imported from `BepInEx.Unity.IL2CPP.Configuration` in addition to the configuration types in `BepInEx.Configuration`.
- **Unity component arrays:** the `GameObject` constructor that accepts component types expects an IL2CPP type array. HudBreakout wraps `Il2CppType.Of<RectTransform>()` in an `Il2CppReferenceArray<Il2CppSystem.Type>`.
- **Child-component collection:** `GetComponentsInChildren` expects an IL2CPP collection, not a regular `System.Collections.Generic.List<T>`. HudBreakout uses `Il2CppSystem.Collections.Generic.List<Graphic>` as a reusable buffer to avoid allocating a new result array during periodic layout measurements.
- **Game enums and types:** add references to the specific interop assemblies that define used types. For this build, `EBodyPart` required `PlayerEnums.dll`.
- **Loader plugin registry:** the old `Chainloader.PluginInfos` access is replaced by `IL2CPPChainloader.Instance.Plugins`. In this build, `Plugins` is enumerated as key/value pairs, so GUID checks use `plugin.Key`.

Use the compiler output to identify exact assembly/type mismatches. Avoid solving those errors by copying runtime DLLs into the mod output; add the appropriate reference and keep it non-copy-local instead.

## 5. Migrate the optional Fika companion separately

HudBreakout builds an optional Fika patch as a separate plugin. Its project must use the same target framework, SPT interop paths, and IL2CPP loader references as the main plugin. The Fika plugin entry point also changed from `BaseUnityPlugin` to `BasePlugin`, with patch initialization in `Load()`.

The companion uses the IL2CPP chainloader plugin registry to check for Fika before looking up and patching Fika-specific types. Keep Fika-specific Harmony targets isolated from the main HUD so the base mod can run without Fika.

A successful compile only verifies that the companion builds against the available SPT 5.0 assemblies. Verify the Fika type names, method signatures, load order, and patch behavior against the exact compatible Fika release before advertising or relying on Fika support. The SPT 5.0 folder used for the HudBreakout migration did not contain Fika, so that runtime integration was not tested.

## 6. Build, package, and verify

Build the main project in Release mode:

```powershell
dotnet build HudBreakout.csproj -c Release -p:SptPath=F:\SPT-5.0-BE
```

The main project builds the companion, packages the DLLs and mod assets, and deploys to `BepInEx\plugins\HudBreakout` when the configured SPT install has a BepInEx plugins directory.

For HudBreakout, the Release build was verified to:

- Compile both `HudBreakout.dll` and `HudBreakout-FikaPatch.dll` with no warnings or errors.
- Create the versioned release archive under `dist`.
- Include the plugin DLLs, themes, localization files, audio files, and README in the archive.
- Deploy both DLLs into the configured SPT plugins directory; the deployed DLL hashes matched the Release outputs.
- Pass `git diff --check`.

After building, launch the game and check the BepInEx log for plugin load errors. Test the HUD in a raid, including configuration, input shortcuts, game-state transitions, combat events, audio, and any optional integrations. A successful build and matching deployed files do not replace an in-game test.

## HudBreakout migration summary

| Area                    | SPT 4.1.6 project                                      | SPT 5.0 migration                                                                                                         |
| ----------------------- | ------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------- |
| Runtime target          | .NET Framework 4.7.2 (`net472`)                        | .NET 10 (`net10.0`) for this installation                                                                                 |
| Game references         | `EscapeFromTarkov_Data\Managed`                        | `BepInEx\interop`                                                                                                         |
| Loader references       | `BepInEx.dll` and Harmony under the old BepInEx layout | `BepInEx.Core`, `BepInEx.Unity.Common`, `BepInEx.Unity.IL2CPP`, `Il2CppInterop.Runtime`, and Harmony under `BepInEx\core` |
| Plugin base/lifecycle   | `BaseUnityPlugin`, `Awake()`                           | `BasePlugin`, `Load()`, plus a registered IL2CPP runtime component                                                        |
| Custom Unity components | Added directly as managed MonoBehaviours               | Registered with `ClassInjector`, with `IntPtr` constructors                                                               |
| UI collection/types     | Mono Unity signatures and .NET collections             | IL2CPP arrays and collections where generated signatures require them                                                     |
| Fika lookup             | Mono chainloader registry                              | `IL2CPPChainloader.Instance.Plugins`                                                                                      |

This migration keeps the existing HUD views, settings, themes, localization, and audio behavior as the goal. The game's API and IL2CPP-generated signatures should still be rechecked whenever targeting another SPT, Tarkov, BepInEx, Unity, or Fika build.
