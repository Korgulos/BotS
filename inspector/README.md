# SWGoH External Inspector — C# source

Izvorni kod lokalnog BepInEx 6 IL2CPP dodatka nalazi se u ovom folderu.
Nastao je iz radne kopije `work/external-inspector/`; stara kopija ostaje kao
lokalni razvojni materijal, a `inspector/` je verzionisani izvor za nove izmene.

Kompletno uputstvo: [Windows i Linux instalacija](../docs/INSTALL_WINDOWS_LINUX.md).

`Inspector.csproj` cilja `net6.0` i koristi **tvoje** BepInEx i generisane interop
biblioteke preko MSBuild parametra `GameBep`. Prvo pokreni BepInEx u igri da bi
nastao `BepInEx/interop/`. Posle ažuriranja igre možda je potrebna regeneracija
interop-a i prilagođavanje izvornog koda promenjenim tipovima igre.

```bash
dotnet build inspector/Inspector.csproj -c Release "-p:GameBep=/path/to/SWGoH/BepInEx"
```

For VS Code, open `BotS.sln` with C# Dev Kit and set the game path in a local
`inspector/Directory.Build.props`. MSBuild reads this file for both editor
diagnostics and terminal builds:

```xml
<Project>
  <PropertyGroup>
    <GameBep Condition="'$(GameBep)' == ''">/path/to/SWGoH/BepInEx</GameBep>
  </PropertyGroup>
</Project>
```

Rezultat: `inspector/bin/Release/net6.0/SWGoH.ExternalInspector.dll`.
Instalira se u `BepInEx/plugins/SWGoH.ExternalInspector/` pored igre.
BepInEx, Unity, EA i generisane DLL biblioteke nisu deo repozitorijuma.
`bin/` i `obj/` su ignorisani. `RpcSchemas.json` je katalog naziva RPC operacija
i tipova, bez vrednosti naloga; nije zamena za stvarne protobuf wire šeme.
