using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ITGmaniaLauncher.Services;

public sealed record PatchResult(bool Success, List<string> AppliedFiles, List<string> Errors);

/// <summary>
/// Deterministic, idempotent patcher that applies our 5 minimal hook edits on top of
/// an upstream Simply Love (Simply-Love/Simply-Love-SM5) theme directory.
/// Shared directly between runtime updates and GitHub Actions CI verification.
/// </summary>
public static class ThemePatcher
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static PatchResult ApplyAll(string themeDir)
    {
        var applied = new List<string>();
        var errors = new List<string>();

        RunHook(themeDir, Path.Combine("Languages", "en.ini"), PatchEnglishIni, applied, errors);
        RunHook(themeDir, Path.Combine("Scripts", "SL-FavoritesHandler.lua"), PatchFavoritesHandler, applied, errors);
        RunHook(themeDir, Path.Combine("BGAnimations", "ScreenSelectMusic overlay", "default.lua"), PatchSelectMusicOverlay, applied, errors);
        RunHook(themeDir, Path.Combine("BGAnimations", "ScreenSelectMusic overlay", "SortMenu", "default.lua"), PatchSortMenuDefault, applied, errors);
        RunHook(themeDir, Path.Combine("BGAnimations", "ScreenSelectMusic overlay", "SortMenu", "SortMenu_InputHandler.lua"), PatchSortMenuInputHandler, applied, errors);

        return new PatchResult(errors.Count == 0, applied, errors);
    }

    private static void RunHook(
        string themeDir,
        string relPath,
        Func<string, string, (string Updated, string? Error)> patchFn,
        List<string> applied,
        List<string> errors)
    {
        var fullPath = Path.Combine(themeDir, relPath);
        if (!File.Exists(fullPath))
        {
            errors.Add($"{relPath}: file not found in upstream Simply Love.");
            return;
        }

        var original = File.ReadAllText(fullPath, Encoding.UTF8);
        var eol = original.Contains("\r\n") ? "\r\n" : "\n";
        var normalized = original.Replace("\r\n", "\n");

        var (updated, error) = patchFn(normalized, relPath);
        if (error != null)
        {
            errors.Add(error);
            return;
        }

        var finalContent = eol == "\r\n" ? updated.Replace("\n", "\r\n") : updated;
        File.WriteAllText(fullPath, finalContent, Utf8NoBom);
        applied.Add(relPath);
    }

    // 1. Languages/en.ini — add DailyRotation & FreshTracks labels
    private static (string, string?) PatchEnglishIni(string content, string relPath)
    {
        if (content.Contains("DailyRotation=", StringComparison.Ordinal))
            return (content, null);

        const string anchor = "TakeABreather=Take a Breather~";
        if (!content.Contains(anchor, StringComparison.Ordinal))
            return (content, $"{relPath}: anchor '{anchor}' not found.");

        const string insertion =
            "TakeABreather=Take a Breather~\n\n" +
            "# Daily Rotation Manager Text\n" +
            "DailyRotation=Daily Rotation\n" +
            "FreshTracks=Online Trending & Sync";

        return (ReplaceFirst(content, anchor, insertion), null);
    }

    // 2. Scripts/SL-FavoritesHandler.lua — cross-pack unfavorite support by song folder name
    private static (string, string?) PatchFavoritesHandler(string content, string relPath)
    {
        if (content.Contains("targetFolderLower", StringComparison.Ordinal))
            return (content, null);

        var pattern = new Regex(
            @"elseif favoritesString then\s*\n" +
            @".*?local checksong = string\.match\(favoritesString,.*?\n" +
            @".*?SOUND:PlayOnce\(THEME:GetPathS\("""", ""_unlock\.ogg""\)\)\s*\n" +
            @"\s*end\s*\n" +
            @"\s*end",
            RegexOptions.Singleline);

        if (!pattern.IsMatch(content))
            return (content, $"{relPath}: expected favorites match block not found (upstream SL-FavoritesHandler.lua may have changed).");

        const string replacement =
@"elseif favoritesString then
            -- Match either the exact pack/song path OR any pack entry for the same song folder
            -- (so pressing F inside 'Spotify Verified - Favorites' cleanly unfavorites the song everywhere!)
            local targetFolderLower = (arr[4] or """"):lower()
            local keptLines = {}
            local removedAny = false

            for line in favoritesString:gmatch(""[^\r\n]+"") do
                local trimmed = line:gsub(""^%s+"", """"):gsub(""%s+$"", """")
                if trimmed:find(""^%-%-%-"") then
                    keptLines[#keptLines + 1] = trimmed
                else
                    local norm = trimmed:gsub(""\\"", ""/"")
                    local slashPos = norm:match(""^.*()/"")
                    local lineFolder = slashPos and norm:sub(slashPos + 1) or norm
                    if norm:lower() == songDir:lower() or (targetFolderLower ~= """" and lineFolder:lower() == targetFolderLower) then
                        removedAny = true
                    else
                        keptLines[#keptLines + 1] = trimmed
                    end
                end
            end

            if removedAny then
                favoritesString = table.concat(keptLines, ""\n"")
                if #favoritesString > 0 then
                    favoritesString = favoritesString .. ""\n""
                end
                if SONGMAN:FindSong(songDir) then
                    local song = SONGMAN:FindSong(songDir)
                    local foundIndex = FindInTable(song, SL[ToEnumShortString(player)].Favorites)
                    if foundIndex then
                        table.remove(SL[ToEnumShortString(player)].Favorites, foundIndex)
                    end
                end
                SCREENMAN:SystemMessage( songTitle .. "" removed from "" .. profileName .. ""'s Favorites."")
                SOUND:PlayOnce(THEME:GetPathS("""", ""Common invalid.ogg""))
            else
                if #favoritesString > 0 and favoritesString:sub(-1) ~= ""\n"" then
                    favoritesString = favoritesString .. ""\n""
                end
                favoritesString = favoritesString .. arr[3] .. ""/"" .. arr[4] .. ""\n"";
                SCREENMAN:SystemMessage(songTitle .. "" added to "" .. profileName .. ""'s Favorites."")
                SOUND:PlayOnce(THEME:GetPathS("""", ""_unlock.ogg""))
            end
        end";

        return (pattern.Replace(content, replacement, 1), null);
    }

    // 3. BGAnimations/ScreenSelectMusic overlay/default.lua — [F] quick-favorite hook + TopSearchBar & RotationManagerOverlay actors
    private static (string, string?) PatchSelectMusicOverlay(string content, string relPath)
    {
        if (!content.Contains("RotationModalActive", StringComparison.Ordinal))
        {
            var codeMsgPattern = new Regex(
                @"(CodeMessageCommand=function\(self, params\).*?\n\tend,)",
                RegexOptions.Singleline);

            if (!codeMsgPattern.IsMatch(content))
                return (content, $"{relPath}: CodeMessageCommand block anchor not found.");

            const string onCmdInsert =
@"$1
	OnCommand=function(self)
		local screen = SCREENMAN:GetTopScreen()
		if screen then
			screen:AddInputCallback(function(event)
				if not event or event.type ~= ""InputEventType_FirstPress"" then return false end
				local btn = event.DeviceInput and event.DeviceInput.button
				if btn == ""DeviceButton_f"" or event.GameButton == ""Select"" then
					local overlay = SCREENMAN:GetTopScreen():GetChild(""Overlay"")
					local sortMenu = overlay and overlay:GetChild(""SortMenu"")
					local songSearch = overlay and overlay:GetChild(""SongSearch"")
					if (sortMenu and sortMenu:GetVisible())
						or (songSearch and songSearch:GetVisible())
						or SL.Global.TopSearchActive
						or SL.Global.RotationModalActive then
						return false
					end
					local p = event.PlayerNumber or GAMESTATE:GetMasterPlayerNumber()
					addOrRemoveFavorite(p)
					local top = SCREENMAN:GetTopScreen()
					if top and top.GetMusicWheel then
						local wheel = top:GetMusicWheel()
						if wheel then
							wheel:Move(1)
							wheel:Move(-1)
							wheel:Move(0)
						end
					end
					return true
				end
				return false
			end)
		end
	end,";

            content = codeMsgPattern.Replace(content, onCmdInsert, 1);
        }

        if (!content.Contains("TopSearchBar.lua", StringComparison.Ordinal))
        {
            const string searchActorAnchor = "LoadActor(\"./SongSearch/default.lua\"),";
            if (!content.Contains(searchActorAnchor, StringComparison.Ordinal))
                return (content, $"{relPath}: anchor '{searchActorAnchor}' not found.");

            const string overlayActors =
                "LoadActor(\"./SongSearch/default.lua\"),\n\n" +
                "\t-- Always-visible top search bar with instant live dropdown ([S] or [Tab] or click)\n" +
                "\tLoadActor(\"./TopSearchBar.lua\"),\n" +
                "\t-- In-game Daily Rotation & Favorites Sync manager ([R] or click or SortMenu)\n" +
                "\tLoadActor(\"./RotationManagerOverlay.lua\"),";

            content = ReplaceFirst(content, searchActorAnchor, overlayActors);
        }

        return (content, null);
    }

    // 4. BGAnimations/ScreenSelectMusic overlay/SortMenu/default.lua — add DailyRotation option
    private static (string, string?) PatchSortMenuDefault(string content, string relPath)
    {
        if (content.Contains("\"DailyRotation\"", StringComparison.Ordinal))
            return (content, null);

        var favOptionPattern = new Regex(@"([ \t]*\{\s*\{\""MixTape\"",\s*\""Preferred\""\}.*?\},)");
        if (!favOptionPattern.IsMatch(content))
            return (content, $"{relPath}: SortMenu Preferred/Favorites option anchor not found.");

        return (favOptionPattern.Replace(content, "$1\n\t\t\t{ {\"FreshTracks\", \"DailyRotation\"} },", 1), null);
    }

    // 5. BGAnimations/ScreenSelectMusic overlay/SortMenu/SortMenu_InputHandler.lua — broadcast OpenRotationManager
    private static (string, string?) PatchSortMenuInputHandler(string content, string relPath)
    {
        if (content.Contains("OpenRotationManager", StringComparison.Ordinal))
            return (content, null);

        const string anchor = "SCREENMAN:SetNewScreen(\"ScreenReloadSongsSSM\")";
        if (!content.Contains(anchor, StringComparison.Ordinal))
            return (content, $"{relPath}: anchor '{anchor}' not found.");

        const string insertion =
            "SCREENMAN:SetNewScreen(\"ScreenReloadSongsSSM\")\n" +
            "\t\t\t\telseif focus.new_overlay == \"DailyRotation\" then\n" +
            "\t\t\t\t\toverlay:playcommand(\"DirectInputToEngine\")\n" +
            "\t\t\t\t\tMESSAGEMAN:Broadcast(\"OpenRotationManager\")";

        return (ReplaceFirst(content, anchor, insertion), null);
    }

    private static string ReplaceFirst(string text, string search, string replace)
    {
        var idx = text.IndexOf(search, StringComparison.Ordinal);
        return idx < 0 ? text : string.Concat(text.AsSpan(0, idx), replace, text.AsSpan(idx + search.Length));
    }
}
