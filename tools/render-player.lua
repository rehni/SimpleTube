-- Used by tools\render-player.ps1: runs player.lua without a window and writes its controls into an ASS file.
local out = mp.get_opt('render-out')
local keys = mp.get_opt('render-keys') or ''
mp.get_osd_size = function() return 1366, 768 end
local create = mp.create_osd_overlay
mp.create_osd_overlay = function(f)
    local o = create(f)
    o.update = function(self)
        local h = io.open(out, 'w')
        h:write('[Script Info]\nScriptType: v4.00+\nPlayResX: 1366\nPlayResY: 768\n\n[V4+ Styles]\n',
            'Format: Name, Fontname, Fontsize, PrimaryColour, Alignment\nStyle: Default,Arial,20,&H00FFFFFF,7\n\n[Events]\n',
            'Format: Layer, Start, End, Style, Text\n')
        for line in (self.data or ''):gmatch('[^\n]+') do h:write('Dialogue: 0,0:00:00.00,9:00:00.00,Default,', line, '\n') end
        h:close()
    end
    return o
end
mp.register_event('playback-restart', function()
    mp.add_timeout(0.3, function()
        for k in keys:gmatch('%S+') do mp.commandv('keypress', k) end
        mp.add_timeout(0.3, function() mp.command('quit') end)
    end)
end)
dofile(mp.get_opt('render-player'))
