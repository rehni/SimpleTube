---
name: look-change
description: Pictures and README of SimpleTube before a release - check all 20 languages, take new README pictures, look at them, update README.md. Run only as a part of the release skill, when the owner said to release; never after each change of the look (things change several times before a release).
---

# Pictures and README before a release

Only when the owner said to release (from the `release` skill). Between releases, after a change of the look,
only check the texts (step 1) and look at the changed place with `tools\test-mode.ps1` when needed; no README pictures.

Talk to the owner in Czech. Everything runs hidden; test windows are drawn off the screen.

1. **Texts**: every key of `[en]` in `files\languages.txt` must exist in all 20 languages (LF line endings,
   no BOM). Quick check in seconds: `powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File tools/check-languages.ps1`
   (exit code 0 = all fine). The look test checks it too: 20 lines `OK    language xx` and no ERROR.
2. **Pictures and tests** (about 4 minutes, in the background):
   ```
   powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File tools/readme-shots.ps1 > "$TEMP/readme-shots.log" 2>&1
   grep -c "OK    language" "$TEMP/simpletube-test/readme-shots/data/test.txt"
   grep "ERROR" "$TEMP/simpletube-test/readme-shots/data/test.txt"
   ```
   It writes `docs\screenshots\` home-dark, home-light, settings, settings-playback, kids-question and pin.
   Other pictures of the run stay in `%TEMP%\simpletube-test\readme-shots\data\*.png`.
3. **Look at the new pictures** (Read them). Never keep a picture that shows this computer's graphics card
   or the user's own history. If a new home picture is clearly worse than the one in git, restore it
   (`git checkout -- docs/screenshots/<name>.jpg`) unless the look of the home page changed.
4. **The player** has its own picture, only when `files\player.lua` changed:
   `tools\render-player.ps1 -Out docs\screenshots\player.jpg -Volume 70 -Keys DOWN -Length 492 -Position 131 -Title "<title>" -Background <1280x720 frame>`,
   then delete `docs\screenshots\*.ass`. Several states side by side: `tools\side-by-side.ps1`.
5. **README.md**: update what the change touches (features, For parents, FAQ). Keep the "Simply …" style.
6. **Commit** without pushing when it belongs to the next version; the repository description on GitHub
   changes only with the release (`release` skill).
