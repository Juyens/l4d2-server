#pragma semicolon 1
#pragma newdecls required

#include <sourcemod>

public Plugin myinfo =
{
	name = "Launcher Big Teams",
	author = "L4D2 Server launcher",
	description = "Lets the ZoneMod plugins work with more than 4 players per team.",
	version = "1.0",
	url = ""
};

// The game caps both at 4. Must load before the config that raises them.
public void OnPluginStart()
{
	RemoveLimit("survivor_limit");
	RemoveLimit("z_max_player_zombies");
}

void RemoveLimit(const char[] name)
{
	ConVar cvar = FindConVar(name);
	if (cvar == null)
	{
		SetFailState("Missing cvar %s", name);
	}
	cvar.SetBounds(ConVarBound_Upper, true, float(MaxClients));
}
