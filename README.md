# Servidor portable de L4D2

Launcher para hostear Left 4 Dead 2 entre amigos y compartirlo por playit.gg, sin abrir puertos en el router. Admite campaña y versus con equipos de más de 4 jugadores (hasta 15 contra 15), competitivo con ZoneMod (también en equipos grandes) y campañas del Workshop.

Para jugar, descarga `L4D2-Server.zip` desde [Releases](../../releases/latest), descomprímelo y abre `L4D2 Server.exe`. La guía para quien lo usa está en [docs/LEEME.txt](docs/LEEME.txt).

## Construir

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Zip
```

Descarga los componentes de `components.json` (versiones y SHA256 fijos), compila los plugins y el launcher, y deja el resultado en `dist\L4D2-Server` y `dist\L4D2-Server.zip`. No hace falta instalar nada: usa el compilador de C# que trae Windows, por eso el código se limita a C# 5.

Reconstruir no toca `server\` ni `config\` dentro de `dist\L4D2-Server`. El zip nunca incluye esas dos carpetas, porque `config\playit.toml` guarda la clave del túnel.

## Dónde está cada cosa

| Ruta | Contenido |
|---|---|
| `src/launcher/ServerConfig.cs` | Traduce las opciones a los `.cfg` del servidor y de los plugins |
| `src/launcher/Playit.cs` | Vinculación con playit, búsqueda del túnel y agente |
| `src/launcher/GameServer.cs` | Descarga con SteamCMD, arranque y parada |
| `src/launcher/CustomMaps.cs` | Lee las campañas del Workshop y se las presta al servidor |
| `src/launcher/GameClient.cs` | Abre el juego antes que el servidor |
| `overlay/left4dead2/cfg/server.cfg` | Ajustes fijos del servidor |
| `build.ps1` | Lista de plugins incluidos |

Si una actualización de L4D2 rompe algo, lo habitual es subir las versiones de `components.json` (Left4DHooks, L4DToolZ y los plugins) y reconstruir.

ZoneMod trae su propio juego de plugins y no puede convivir con el de equipos grandes. Por eso va en `files\overlay_competitive`, y `ServerConfig.cs` cambia uno por otro según el modo elegido. Hasta 4 por equipo se usan sus configuraciones oficiales. Con más se usa `zmbig`, que `build.ps1` deriva de `zonemod`: `src/plugins/launcher_big_teams.sp` quita el tope de 4 del juego y `ServerConfig.cs` escribe los límites según el tamaño del equipo.

## Créditos

El launcher solo reúne y configura el trabajo de otros, y cada componente conserva su licencia: [SourceMod y Metamod](https://www.sourcemod.net/), [L4DToolZ](https://github.com/lakwsh/l4dtoolz), [Left4DHooks](https://github.com/SilvDev/Left4DHooks), [plugins de HarryPotter](https://github.com/fbef0102/L4D1_2-Plugins), [plugins de MoYu](https://github.com/Target5150/MoYu_Server_Stupid_Plugins), [Left 4 Fix](https://github.com/LuxLuma/Left-4-fix), [Actions](https://github.com/Vinillia/actions.ext), [Source Scramble](https://github.com/nosoop/SMExt-SourceScramble), [L4D2 Competitive Rework](https://github.com/SirPlease/L4D2-Competitive-Rework) (ZoneMod) y [playit](https://github.com/playit-cloud/playit-agent). Las direcciones y versiones exactas de todos están en `components.json`.
