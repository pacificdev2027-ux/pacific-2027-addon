# Pacific 2027 (DCM add-on)

Pacific 2027 on the current Dynamic Campaign Mod, with the 2027 missile war and commander intent.

## Needs
- **Keel** (Workshop 3835527459) or **Anchor Chain** (3380210757): the mod loader. Keel checks the add-on against your
  game version, starts it on its own so it cannot take other mods down, and lists it in its report (Ctrl+Shift+K).
- **Dynamic Campaign Mod** 1.0.3 or later (3813157776). The loader skips the add-on if it is missing.
- **Pacific 2027 - Dynamic Campaign** (3820272150): keep it switched on for its unit and ammunition files
  (fixed DF-21/DF-26 ranges, Kongo SM-3s and others). Its own campaign stays separate.
- The unit mods the campaign uses: see notes/units-audit.md in the project for the list and the optional ones.

## Works with
- **R.A.T.S. Rigging** (3843688859), optional: the add-on starts through it and its settings get a tab in Options.
  Without it the settings are in BepInEx\config\local.pacific2027.dcm.cfg.
- **Dynamic Campaign / Pacific · Advanced Options** (3820008659): its Dynamic Campaign part works in this campaign as in
  any DCM campaign (start options, shipyard additions, strike hints). Its "Pacific 2027" part is for the fork's campaign only.

## In the game
- Missile strikes on you play out in the background; your defenders in reach always fire. You are alerted only when a
  strike does real damage (Options or the config file: "Alert at damage").
- Admiralty > Command > a fleet or sector (or a task force's mission panel, or a base screen): COMMANDER'S INTENT.
  Type the order in plain words; the staff reads it back ("Understood: ...") before you press Issue. Or use the choices: Pick the objective, aim, acceptable losses and time
  allowed; the commander replies with a plan and carries it out.
- Or choose "A class of targets in a region" (e.g. shore batteries in mainland China): the staff lists every known target,
  spreads missiles across them, hands them to the bases and carriers under that command for air raids, and keeps going
  until each is silenced. Give it to your own theatre node to use every base, carrier and brigade you have.
- Or choose "A staff task": hunt submarines / intercept surface groups / close a sea area, defend an area, keep places
  supplied (supply priority and airlifts as stocks run short), or keep munitions production up.
- Staff button (left strategy bar): missile strikes (new, results, your launchers), production (levels, upkeep, rush orders), supply (convoys, airlifts), orders.
- Map: salvos, interceptors, missile brigades (triangles) and batteries (squares); hover for details.
- 06:00 every day: INTSUM in your messages.
