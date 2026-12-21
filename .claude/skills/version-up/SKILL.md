---
name: version-up
description: Bump the version of the NuGet packages and the Claude plugin.
argument-hint: "[new version, e.g. 0.16.0]"
disable-model-invocation: true
---

Set the version to `$ARGUMENTS`. If no version is given, bump the minor part of the current one (`0.15.0` → `0.16.0`).

All six files hold the same version. Edit only these, don't search:

- `src/MartinDrozdik.DDD/MartinDrozdik.DDD.csproj` (`<Version>`)
- `src/MartinDrozdik.DDD.Options/MartinDrozdik.DDD.Options.csproj` (`<Version>`)
- `src/MartinDrozdik.DDD.Web/MartinDrozdik.DDD.Web.csproj` (`<Version>`)
- `src/MartinDrozdik.DDD.Testing/MartinDrozdik.DDD.Testing.csproj` (`<Version>`)
- `claude/.claude-plugin/plugin.json` (`"version"`)
- `.claude-plugin/marketplace.json` (`plugins[0].version`)

Leave `src/MartinDrozdik.DDD.Testing.Generators` alone: it has its own version line.

Don't build, test or commit. Reply with the old and the new version.
