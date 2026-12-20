# Quaxly.Party match host (prebuilt)

This directory contains the .NET 10 build of the open-source
[Quaxly.Party](https://git.192168066.xyz/Quaxly/Quaxly.Party) match host
(Apache-2.0, see `LICENSE.Quaxly.Party`). It is spawned as a loopback child
process by the Node server when the game `Managed` assemblies and
`rainier-data` are mounted, and provides authoritative friend battles,
casual/ranked matchmaking and disconnect recovery.

Built from upstream commit `a30cec6a414f2136ce4bf796e6e75e6abe50283c`
(`dotnet publish -c Release -p:UseAppHost=false -p:DebugType=None`).
Game assemblies are **not** included; they are loaded at runtime from
`RAINIER_ASSEMBLY_PATH` (container path `/opt/rainier.assembly`).
