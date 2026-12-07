# Draft: request to Parallax Continued (not posted)

Target: a new issue on `github.com/Gameslinx/Parallax-Continued`. Status: **not sent. Owner, 2026-12-04: "We'll not be
requesting support from parallax at the moment."** Kept for reference; our own ground detail is looks step B5.
It names the project and links nothing private; the owner decides whether to post it and from which account.

---

**Title:** Feature request: a Kopernicus-optional mode, or an API for bodies created at runtime

Hi, and thanks for Parallax Continued.

I'm working on a KSP 1.12 mod that generates star systems while the game runs. It keeps a fixed pool of placeholder
bodies (cloned from stock bodies at startup) and re-skins them when the player loads another system: radius, orbit,
atmosphere, scaled mesh and textures, and a custom PQSMod for the terrain. Because the bodies change at runtime, the mod
can't use Kopernicus (Kopernicus builds the system once, at load), and it refuses to load next to it.

Players would love Parallax on these generated planets. Today that isn't possible: Parallax Continued references
Kopernicus throughout (its PQS mods derive from Kopernicus's loader types, and the config loader, scatter manager,
biome lookup and scaled system call into it), so it can't load without `Kopernicus.dll`.

Would either of these be possible?

1. **A Kopernicus-optional build.** Keep the Kopernicus-specific parts (config parsing, the ModLoader PQS mods,
   OnDemand, the scaled-version patch) behind a soft dependency (reflection, or a separate compatibility assembly),
   so the terrain shader and scatter system can run on stock-defined bodies without Kopernicus installed.
2. **A small runtime API** for bodies that are not Kopernicus bodies. For example:
   - register or replace a body's terrain and scatter settings from code (body name plus the same values the configs
     carry, with textures passed as `Texture2D`s or GameDatabase URLs);
   - re-apply a body after it has been re-skinned (new radius or terrain), and remove a body's settings.

   We would call it by reflection, so Parallax would not depend on us.

We're happy to test builds and to share what we learn about running on runtime bodies. If you would accept a pull
request for either of these, could you say which licence contributions would fall under? The repository doesn't have
a licence file at the moment.

Thanks for considering it.
