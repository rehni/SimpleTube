-- Used by tools\render-player.ps1: runs player.lua without a window and writes its controls into an ASS file.
local out = mp.get_opt('render-out')
local keys = mp.get_opt('render-keys') or ''
mp.get_osd_size = function() return 1366, 768 end
-- a pretended length and position of the video, for README pictures
local fake = { duration = tonumber(mp.get_opt('render-length')) or 0, ['time-pos'] = tonumber(mp.get_opt('render-position')) or 0 }
if fake.duration > 0 then
    local observe, number = mp.observe_property, mp.get_property_number
    mp.observe_property = function(name, kind, fn)
        if fake[name] then return observe(name, kind, function(n) fn(n, fake[name]) end) end
        return observe(name, kind, fn)
    end
    mp.get_property_number = function(name, def) if fake[name] then return fake[name] end return number(name, def) end
    local property = mp.get_property      -- the position counts only for a YouTube address
    mp.get_property = function(name, def) if name == 'path' then return 'https://www.youtube.com/watch?v=render' end return property(name, def) end
end
-- -Next: the pictures of overlay-add are drawn as gray rectangles; the second file of the playlist is the next video of the queue
local pictures, frozen, freeze = {}, false, false
if mp.get_opt('render-next') then
    local commandv, property, started = mp.commandv, mp.get_property, 0
    mp.commandv = function(c, ...)
        local a = { ... }
        if c == 'overlay-add' then pictures[tonumber(a[1]) + 1] = { tonumber(a[2]), tonumber(a[3]), tonumber(a[7]), tonumber(a[8]) } return end
        if c == 'overlay-remove' then pictures[tonumber(a[1]) + 1] = nil return end
        return commandv(c, ...)
    end
    mp.register_event('start-file', function() started = started + 1; if started == 2 then freeze = true; mp.add_timeout(0.5, function() mp.command('quit') end) end end)
    mp.get_property = function(name, def) if name == 'path' then return 'https://www.youtube.com/watch?v=' .. (started < 2 and 'first' or 'next') end return property(name, def) end
end
local create = mp.create_osd_overlay
mp.create_osd_overlay = function(f)
    local o = create(f)
    o.update = function(self)
        if frozen then return end
        local h = io.open(out, 'w')
        h:write('[Script Info]\nScriptType: v4.00+\nPlayResX: 1366\nPlayResY: 768\n\n[V4+ Styles]\n',
            'Format: Name, Fontname, Fontsize, PrimaryColour, Alignment\nStyle: Default,Arial,20,&H00FFFFFF,7\n\n[Events]\n',
            'Format: Layer, Start, End, Style, Text\n')
        for line in (self.data or ''):gmatch('[^\n]+') do h:write('Dialogue: 0,0:00:00.00,9:00:00.00,Default,', line, '\n') end
        for _, p in pairs(pictures) do
            -- rounded like the real pictures (WriteBgra in MainWindow.cs): radius 12 at a screen 768 high
            local _, oh = mp.get_osd_size()
            local r = 12 * (oh or 768) / 768
            local k, x1, y1, x2, y2 = r * 0.4477, p[1], p[2], p[1] + p[3], p[2] + p[4]
            h:write(string.format('Dialogue: 1,0:00:00.00,9:00:00.00,Default,{\\an7\\pos(0,0)\\bord0\\shad0\\1c&H8A7A6A&\\p1}m %.1f %.1f l %.1f %.1f b %.1f %.1f %.1f %.1f %.1f %.1f l %.1f %.1f b %.1f %.1f %.1f %.1f %.1f %.1f l %.1f %.1f b %.1f %.1f %.1f %.1f %.1f %.1f l %.1f %.1f b %.1f %.1f %.1f %.1f %.1f %.1f{\\p0}\n',
                x1 + r, y1, x2 - r, y1, x2 - k, y1, x2, y1 + k, x2, y1 + r,
                x2, y2 - r, x2, y2 - k, x2 - k, y2, x2 - r, y2,
                x1 + r, y2, x1 + k, y2, x1, y2 - k, x1, y2 - r,
                x1, y1 + r, x1, y1 + k, x1 + k, y1, x1 + r, y1))
        end
        h:close()
        if freeze then frozen = true end      -- the first drawing of the next video is the screen wanted
    end
    return o
end
-- the screen of a video that did not load: drawn once, then mpv ends before player.lua closes by itself
if mp.get_opt('render-failed') then
    mp.register_event('end-file', function() mp.add_timeout(0.5, function() mp.command('quit') end) end)
end
mp.register_event('playback-restart', function()
    if mp.get_opt('render-next') then return end
    mp.add_timeout(0.3, function()
        for k in keys:gmatch('%S+') do mp.commandv('keypress', k) end
        mp.add_timeout(0.3, function() mp.command('quit') end)
    end)
end)
dofile(mp.get_opt('render-player'))
