# quietclean (lead, 2026-12-29)

User: "remove the non-unity build code from the project. Anything not needed for this builds server or client like old
godot or electron builds can be removed" and "removed the alerts and information on what the AI is doing and what's being
attacked the notifications are just annoying".

- Legacy clients removed (e6c723f0): godot/, client/ (PixiJS), desktop/ (Electron), their tests, tools, CI workflows and
  dependencies; the server's SERVE_CLIENT development path. The Unity client and the Node server are untouched otherwise.
- Quiet alerts: no "X is under attack" banner, sound or event-log line (the minimap ping and the alert key stay), no
  onboarding hint about it; the server no longer sends "is under attack", "walls breached", "is contested", per-battle
  reports ("N friendly units lost near X"), or AI-intent notices (scouted your X, artillery ranging, commander style,
  allied relief, rivals allying). Battles still feed the end-of-match report. Tide/Mire notices: lane tidemass.

## Release notes
### Interface
- Fewer interruptions: no more pop-ups about what the AI is planning or which of your positions is under attack. The minimap still pings fights, and the alert key still jumps to the latest one.
### Fixes
- The download no longer carries any leftovers of the old browser and Electron clients; the project is Unity and the Node server only.
