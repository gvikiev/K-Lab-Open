# External agent (MCP): talk your photos over with an assistant

An assistant program with MCP support (Claude Desktop, LM Studio and others) can read what has been measured here on your photos: "which frames
of the series have blown highlights", "how do these three differ", "what to change next time". The app works without it; access is off by default.

## Switch it on

1. **Settings** → `External agent (MCP)`.
2. `Add folder` for each session folder: subfolders are not read.
3. Tick `Let an agent read the folders below`.
4. The frames have to be analysed here (`Analyse all` in Review): the agent analyses nothing itself.

## Connect the assistant

1. Press `Copy configuration`.
2. Paste it into your program's MCP configuration. LM Studio: the Program tab → Install → Edit mcp.json. Claude Desktop: Settings → Developer → Edit Config.
3. If the file already has an mcpServers section, add only the k200d entry to it, not the whole text.
4. Restart the assistant program and ask it "show me which photo folders you can read".

A model in LM Studio needs tool use. Ollama does not connect to MCP servers by itself - a client program is needed. The client starts the server;
K-Lab may be closed.

## What the agent gets

- Numbers of folders and frames, your ratings and marks.
- Shot settings and measurements: exposure, tones, white balance, focus point, verdicts of the analysis.
- Advice of the built-in rules (not your rule packs, not local AI findings).
- Only with `Also share saved model reviews`: the text a model wrote about a photo, with its name and date.

File and folder names, EXIF and recognised text are never sent, and the agent sees no picture unless you allow it (next section). By itself it cannot use the camera or change anything.

Frames of the chosen folders that have no analysis yet are analysed in the background while the agent is on (in a plain folder the results go to the program's cache, nothing is written into the folder), so the agent does not meet "no analysis". The session open in Session analyses its own frames.

## Reduced pictures

With `Also let it see reduced pictures` ticked, the agent can ask for one frame as a picture: a JPEG of at most 1024 px on the long side, made at that moment, without EXIF, file name or colour profile, and never saved. With it the agent can judge framing, light, the subject and obvious faults, not fine focus or noise. **The picture goes to the service behind the agent's model**, often a cloud one: tick it only if you are fine with that. Off by default; every request is written to the call journal (`mcp_*.log`) as a count, never the picture.

## Ready scenarios

The server offers the agent working methods, as MCP prompts: a professional Pentax K200D photographer ("professional_photographer"), a review of a session ("critique_session"), the next shot from the last frame ("fix_next_shot") and five scenarios with a plan, the numbers to check and the points where it must stop: portrait ("portrait"), landscape on a tripod ("landscape"), still life or product on a tripod ("still_life"), copying a flat original ("copy_reproduction") and the night sky ("astro_long_exposure"). The agent also knows what the K200D itself can do (taken from its manual) and which settings only you can change on the body: the mode dial, the AF point, the lens, Custom Image. After a shot the agent gets the measurements of that shot together with what your local AI models measured (faces, subject against background, depth, pose, counts of text regions and object classes - numbers and fixed names only, never the text they read); if the local AI is still working, the agent reads the frame again a little later. With **Also let it see reduced pictures** on, the shot's reduced picture (at most 1024 px, no metadata, never stored) comes with the answer. To save the agent steps it also has one call for the newest frame (analysis, advice and the next exposure change as a setting, never more than a stop), a wait for an analysis that is still being made, a question whether a request can be taken now, and for every request a clear "is it final, what next" answer. How to start one depends on the client: in Claude Desktop they are in the prompt menu.

## Camera settings

With `Also share camera settings` ticked, the agent can ask how the camera is set now: mode, shutter speed, aperture, ISO, exposure compensation, white balance, metering, flash, focus mode, JPEG quality, free shots. That is what the app itself read from the camera while Session is open; the answer says how many seconds ago. With Session closed or the camera unplugged the answer is marked stale or empty.

The agent never reaches the camera and cannot change a setting; the serial number, the lens name and the firmware are never shared. Untick the box or close the app and the values disappear.

## Settings and shots on the agent's request

With `Let an agent ask to change settings and take shots` ticked, the agent can **ask** to change camera settings or take a Test Shot or a real shot. A Test Shot is the K200D's substitute for Live View (the body has none): a real exposure - the shutter moves and a raised flash fires - saved as a JPEG even when RAW is selected, analysed once and never kept or counted, so the agent gets its numbers only in the answer to its request. It does nothing itself: for every request the app opens a window "An assistant asks..." showing what would be done and the assistant's own words. Only after `Allow` does the command go to the camera; `Decline`, Esc, Enter and closing the window all decline. No answer within a minute declines too, and three refusals in ten minutes pause the agent for five.

- The agent first "proposes" settings: the app checks the values and says which it would send and which the camera chooses itself in its present mode (only a person can turn the mode dial). A proposal sends nothing.
- It works while a session is open and the camera is connected and not busy, through the same disk checks and the same path as your own clicks. A shot is saved in the session like yours.
- The agent cannot touch Bulb, the mode dial, the picture tone, importing from the buffer, series or the automatic exposure loop.
- It can be stopped at any time: the agent calls "stop", you press the app's Cancel. It works only while the app is open; untick the box and the channel closes at once.

## Where it goes

What the agent reads reaches the model it works with. A cloud model means the cloud; a model on this computer in LM Studio keeps it here, as
long as the assistant program itself sends nothing.

## Switch off and check

- Untick `Let an agent read the folders below`: a running server stops answering at once.
- Changes to folders or ticks apply to a running server at its next call - no restart. A tool that is switched off answers "not_allowed" and says what to switch on. If the assistant shows no K-Lab tools at all, restart it once.
- Every request is journalled next to the other logs: mcp_*.log in the log folder (which frame, when, which client; not the data).

## It does not work

- "not_allowed": the access it names is off here - switch it on in Settings → External agent and ask again; no restart is needed.
- A frame has no analysis, or an outdated one: analyse the frames here again.
- You moved the app to another folder: copy the configuration again.
