# RollCall

A Dalamud plugin that looks up a whole list of players and turns it into a spreadsheet.

1. Add players: any free company (Lodestone link), your own free company, your friends, a linkshell, everyone in your current duty, a list of names, or a player search.
2. Press **Look up**. The plugin searches them one by one, without the game's search window.
3. Group by status (online or offline), free company, FC house (district and ward), current zone, world or job, then save an `.xlsx` or copy the table.

Open it with `/rollcall`. The minimize button shrinks it to a small bar while searches go on.

![The RollCall window, with made-up players](docs/window.png)

## Good to know

- The search only finds players who are online and visible to it. Everyone else is marked "Not found".
- Your friends and the members of your own free company are read from the game's own lists instead, so they show up in duties and on other worlds too, and need no search. Under **Friends**, opening the game's friend list is enough to copy it.
- Free companies and their house addresses come from the Lodestone, which can be behind the game. This works for offline players too. To find them, player names are sent to the Lodestone's own search; turn off "Find FC houses" to avoid that.
- In a duty, your party, your alliance and everyone else in view join the list by themselves. Turn off "Add automatically" under **Duty** to add them only on request. PvP is left out.
- The pause between searches grows by itself when the game turns searches down.
- Nothing about players is stored: the list is gone when the plugin unloads, unless you save it.
- Searches are automatic requests to the game server. The official Dalamud repository does not accept that, so this is for a custom repository or local use.

## Preview

`tools/RollCall.UiPreview` draws the real window to PNG files without the game, with made-up players.

## Build

`dotnet build src/RollCall -c Release`, then add `src/RollCall/bin/Release/RollCall.dll` under Dev Plugin Locations in `/xlsettings`.
