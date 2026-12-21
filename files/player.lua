-- Playback in mpv: simple controls and a log for statistics.
--   left click = pause / resume, click on the timeline = seek, right button, Esc, Backspace, Delete, Q, Stop = quit
-- Options (script-opts): player-opening, player-closing = texts while loading and closing, player-noads = note under the loading text, player-log = where to write, player-start = "id:seconds;id:seconds" (where to continue),
--   player-accent = the accent color of the application as BBGGRR (red when missing),
--   player-cannot-play, player-back, player-why-<reason> = texts when the clicked video does not load (reasons in why_of),
--   player-signin = a file with the YouTube sign-in (cookies) for a video YouTube gives only to a signed-in user (robot check),
--   player-signin-age=yes also for adults (the window offers the sign-in for them)
-- Written lines (separated by tabs):
--   START     id
--   POSITION  id position maximum duration watched        (every 30 s, so that nothing is lost when the computer is switched off)
--   END       id position maximum duration watched reason
--   FRAMES    id dropped fps height                        (before POSITION and END: frames the computer did not manage to show)
--   SIGNIN    address reason                               (tried again with the YouTube sign-in)
--   CLOSING
--   ERROR     address reason                               (a video that did not load; when it is the first one, the player says why and closes instead of playing another video,
--                                                          or closes at once when the sign-in would help: the window of SimpleTube explains that)

local msg = require 'mp.msg'
local log_file = mp.get_opt('player-log')
local text_opening, text_closing = mp.get_opt('player-opening') or '…', mp.get_opt('player-closing') or '…'
local accent = (mp.get_opt('player-accent') or ''):match('^%x%x%x%x%x%x$') or '2F12E0'
local text_noads = mp.get_opt('player-noads') or ''      -- loading takes a while, the user should know why
local text_cannot, text_back = mp.get_opt('player-cannot-play') or '', mp.get_opt('player-back') or ''
local failed_reason = ''           -- shown in state 'failed'
local start_at = {}
for id, s in (mp.get_opt('player-start') or ''):gmatch('([%w_-]+):(%d+)') do start_at[id] = tonumber(s) end

local cur_id, cur_path
local loaded_any = false           -- a video of the queue has loaded
local pos, max_pos, duration, watched = 0, 0, 0, 0
local state = 'loading'            -- loading / playing / failed / quit
local visible_until = 0
local volume_open = false          -- the volume slider is shown: mouse over the speaker or the slider
local volume_until = 0             -- ... or for a while after a change by the wheel or the keys
local dragging = false             -- the volume slider is being dragged
local ov = mp.create_osd_overlay('ass-events')

local function log_line(...)
    local line = table.concat({...}, '\t')
    msg.info(line)
    if not log_file then return end
    local f, err = io.open(log_file, 'a')
    if not f then msg.error('cannot write: ' .. tostring(err)) return end
    f:write(line, '\n')
    f:close()
end
local function num(x) return string.format('%.0f', x) end

-- ---------------- drawing ----------------
local function time(s)
    s = math.floor(s)
    local h, m = math.floor(s / 3600), math.floor(s / 60) % 60
    if duration >= 3600 then return string.format('%d:%02d:%02d', h, m, s % 60) end
    return string.format('%d:%02d', m, s % 60)
end
local function rect(x1, y1, x2, y2, color, alpha)
    return string.format('{\\an7\\pos(0,0)\\bord0\\shad0\\1c&H%s&\\1a&H%s&\\p1}m %.0f %.0f l %.0f %.0f %.0f %.0f %.0f %.0f{\\p0}',
        color, alpha, x1, y1, x2, y1, x2, y2, x1, y2)
end
-- an arc of a sound wave around (cx, cy): radius r, thickness t, 45 degrees up and down; a cubic curve on both sides of the stroke
local function wave(cx, cy, r, t, alpha)
    local a = math.rad(45)
    local function side(rr)
        local k = 4 / 3 * math.tan(a / 2) * rr
        local x0, y0 = cx + rr * math.cos(a), cy - rr * math.sin(a)
        return x0, y0, x0 + k * math.sin(a), y0 + k * math.cos(a), x0 + k * math.sin(a), cy + rr * math.sin(a) - k * math.cos(a), x0, cy + rr * math.sin(a)
    end
    local o = { side(r + t / 2) }
    local i = { side(r - t / 2) }
    return string.format('{\\an7\\pos(0,0)\\bord0\\shad0\\1c&HFFFFFF&\\1a&H%s&\\p1}m %.1f %.1f b %.1f %.1f %.1f %.1f %.1f %.1f l %.1f %.1f b %.1f %.1f %.1f %.1f %.1f %.1f{\\p0}',
        alpha, o[1], o[2], o[3], o[4], o[5], o[6], o[7], o[8], i[7], i[8], i[5], i[6], i[3], i[4], i[1], i[2])
end
local function triangle(x, y, v)
    return string.format('{\\an7\\pos(0,0)\\bord0\\shad0\\1c&HFFFFFF&\\p1}m %.0f %.0f l %.0f %.0f %.0f %.0f{\\p0}',
        x, y, x + v * 0.9, y + v / 2, x, y + v)
end
local function text(x, y, an, size, t, extra)
    t = t:gsub('\\', '/'):gsub('{', '('):gsub('}', ')'):gsub('\n', ' ')
    return string.format('{\\an%d\\pos(%.0f,%.0f)\\q2\\bord0\\shad0\\b1\\fs%.0f\\1c&HFFFFFF&%s}%s', an, x, y, size, extra or '', t)
end
local function layout()
    local w, h = mp.get_osd_size()
    if not w or w < 10 then return nil end
    local s = h / 768
    return w, h, s, { x1 = 190 * s, x2 = w - 225 * s, y = h - 45 * s, top = h - 90 * s,
        -- volume: speaker at the very bottom right, a vertical slider above it (hl = left edge of the column)
        hl = w - 90 * s, hlx = w - 45 * s, hl_top = h - 290 * s, hl_bottom = h - 110 * s, hl_panel = h - 315 * s }
end

local function draw()
    local w, h, s, bar = layout()
    if not w then return end
    ov.res_x, ov.res_y = w, h
    local e = {}
    if state == 'failed' then
        e[1] = rect(0, 0, w, h, '000000', '00')
        e[2] = text(w / 2, h / 2 - 60 * s, 5, 44 * s, text_cannot)
        -- each sentence on its own line (libass does not wrap positioned text)
        local why, y = (mp.get_opt('player-why-' .. failed_reason) or ''):gsub('([%.!?。])%s+', '%1\n'), h / 2 + 10 * s
        for line in why:gmatch('[^\n]+') do e[#e + 1] = text(w / 2, y, 8, 30 * s, line, '\\b0\\1c&HDDDDDD&'); y = y + 44 * s end
        e[#e + 1] = text(w / 2, h - 80 * s, 5, 24 * s, text_back, '\\b0\\1c&H999999&')
    elseif state ~= 'playing' then
        e[1] = rect(0, 0, w, h, '000000', '00')
        e[2] = text(w / 2, h / 2, 5, 48 * s, state == 'quit' and text_closing or text_opening)
        if state ~= 'quit' and text_noads ~= '' then e[3] = text(w / 2, h / 2 + 70 * s, 5, 28 * s, text_noads, '\\b0\\1c&HAAAAAA&') end
    else
        local pause = mp.get_property_bool('pause')
        if not pause and mp.get_time() > visible_until then ov:remove() return end
        e[#e + 1] = rect(0, 0, w, 70 * s, '000000', '50')
        e[#e + 1] = text(28 * s, 35 * s, 4, 32 * s, mp.get_property('media-title') or '',
            string.format('\\clip(0,0,%.0f,%.0f)', w - 28 * s, 70 * s))
        e[#e + 1] = rect(0, bar.top, w, h, '000000', '50')
        if pause then
            e[#e + 1] = triangle(28 * s, bar.y - 19 * s, 38 * s)
            e[#e + 1] = rect(w / 2 - 80 * s, h / 2 - 80 * s, w / 2 + 80 * s, h / 2 + 80 * s, '000000', '50')
            e[#e + 1] = triangle(w / 2 - 38 * s, h / 2 - 50 * s, 100 * s)
        else
            e[#e + 1] = rect(28 * s, bar.y - 18 * s, 39 * s, bar.y + 18 * s, 'FFFFFF', '00')
            e[#e + 1] = rect(48 * s, bar.y - 18 * s, 59 * s, bar.y + 18 * s, 'FFFFFF', '00')
        end
        e[#e + 1] = text(bar.x1 - 18 * s, bar.y, 6, 24 * s, time(pos))
        e[#e + 1] = text(bar.x2 + 18 * s, bar.y, 4, 24 * s, time(duration))
        local p = duration > 0 and math.min(1, pos / duration) or 0
        local px = bar.x1 + (bar.x2 - bar.x1) * p
        e[#e + 1] = rect(bar.x1, bar.y - 7 * s, bar.x2, bar.y + 7 * s, 'FFFFFF', '90')
        e[#e + 1] = rect(bar.x1, bar.y - 7 * s, px, bar.y + 7 * s, accent, '00')
        e[#e + 1] = rect(px - 7 * s, bar.y - 17 * s, px + 7 * s, bar.y + 17 * s, 'FFFFFF', '00')
        -- speaker and the vertical volume slider above it
        -- the speaker with its three waves is centered above the slider
        local rx, ry = bar.hlx - 24 * s, bar.y
        e[#e + 1] = string.format('{\\an7\\pos(0,0)\\bord0\\shad0\\1c&HFFFFFF&\\p1}m %.0f %.0f l %.0f %.0f %.0f %.0f %.0f %.0f %.0f %.0f %.0f %.0f{\\p0}',
            rx, ry - 7 * s, rx + 9 * s, ry - 7 * s, rx + 24 * s, ry - 19 * s, rx + 24 * s, ry + 19 * s, rx + 9 * s, ry + 7 * s, rx, ry + 7 * s)
        local hl = mp.get_property_number('volume', 100)
        -- how loud, seen without the slider: 1 to 3 waves (up to a third, two thirds, more), the others faint
        if hl >= 0.5 then
            local loud = hl <= 100 / 3 and 1 or hl <= 200 / 3 and 2 or 3
            for i = 1, 3 do e[#e + 1] = wave(rx + 12 * s, ry, (10 + 8 * i) * s, 3 * s, i <= loud and '00' or 'B0') end
        end
        if hl < 0.5 then
            -- silent: the speaker is crossed out by a red line
            local ax, ay, bx, by, t = rx - 5 * s, ry - 23 * s, rx + 30 * s, ry + 23 * s, 2.5 * s
            local dx, dy = (by - ay) / 58 / s * t, (ax - bx) / 58 / s * t
            e[#e + 1] = string.format('{\\an7\\pos(0,0)\\bord0\\shad0\\1c&H2F12E0&\\p1}m %.0f %.0f l %.0f %.0f %.0f %.0f %.0f %.0f{\\p0}',
                ax + dx, ay + dy, bx + dx, by + dy, bx - dx, by - dy, ax - dx, ay - dy)
        end
        local hy = bar.hl_bottom - (bar.hl_bottom - bar.hl_top) * math.min(100, hl) / 100
        if volume_open or dragging or mp.get_time() <= volume_until then
            e[#e + 1] = rect(bar.hl, bar.hl_panel, w, bar.top, '000000', '50')
            e[#e + 1] = rect(bar.hlx - 7 * s, bar.hl_top, bar.hlx + 7 * s, bar.hl_bottom, 'FFFFFF', '90')
            e[#e + 1] = rect(bar.hlx - 7 * s, hy, bar.hlx + 7 * s, bar.hl_bottom, accent, '00')
            e[#e + 1] = rect(bar.hlx - 18 * s, hy - 7 * s, bar.hlx + 18 * s, hy + 7 * s, 'FFFFFF', '00')
        end
    end
    ov.data = table.concat(e, '\n')
    ov:update()
end

-- ---------------- volume ----------------
-- Remembered in volume.txt next to the file with statistics.
local volume_file = log_file and log_file:gsub('[^/\\]+$', 'volume.txt')
if volume_file then
    local f = io.open(volume_file, 'r')
    local v = f and tonumber(f:read('*l') or '')
    if f then f:close() end
    -- at least 20, so that the next video does not start silent
    if v then mp.set_property_number('volume', math.max(20, math.min(100, v))) end
end
local function set_volume(v, no_save)
    v = math.max(0, math.min(100, math.floor(v + 0.5)))
    mp.set_property_number('volume', v)
    if volume_file and not no_save then
        local f = io.open(volume_file, 'w')
        if f then f:write(num(v), '\n') f:close() end
    end
end

-- ---------------- controls ----------------
local function show() visible_until = mp.get_time() + 3; draw() end
local function pause() if state == 'playing' then mp.commandv('cycle', 'pause'); show() end end
local function follow_mouse(no_save)
    local _, y = mp.get_mouse_pos()
    local w, h, s, bar = layout()
    if w then set_volume((bar.hl_bottom - y) / (bar.hl_bottom - bar.hl_top) * 100, no_save) end
    show()
end
local function click(ev)
    if ev.event == 'up' then
        if dragging then dragging = false; follow_mouse() end
        return
    elseif ev.event ~= 'down' and ev.event ~= 'press' then return end
    if state == 'failed' then quit() return end
    if state ~= 'playing' then return end
    local x, y = mp.get_mouse_pos()
    local w, h, s, bar = layout()
    -- the slider is visible only with the other controls; when it is not, this is an ordinary click into the video
    local visible = (mp.get_property_bool('pause') or mp.get_time() <= visible_until) and (volume_open or mp.get_time() <= volume_until)
    if w and visible and x >= bar.hl and y >= bar.hl_panel and y < bar.top then
        dragging = ev.event == 'down'
        follow_mouse(dragging)
    elseif w and y >= bar.top and x >= bar.hl then
        volume_open = true; show()      -- speaker: only show the controls with the volume slider
    elseif w and y >= bar.top and x >= bar.x1 - 12 * s then
        if x > bar.x2 + 12 * s or duration <= 0 then show() return end
        local p = math.max(0, math.min(1, (x - bar.x1) / (bar.x2 - bar.x1)))
        mp.commandv('seek', tostring(p * math.max(0, duration - 5)), 'absolute')
        show()
    else pause() end
end
local function quit()
    if state == 'quit' then return end
    state = 'quit'
    mp.set_property_bool('pause', true)
    draw()
    log_line('CLOSING')
    mp.add_timeout(0.1, function() mp.command('quit') end)
end
mp.add_forced_key_binding('MBTN_LEFT', 'click', click, {complex = true})
for i, k in ipairs({'MBTN_RIGHT', 'MBTN_BACK', 'ESC', 'BS', 'DEL', 'q', 'Q', 'STOP', 'GO_BACK'}) do
    mp.add_forced_key_binding(k, 'quit' .. i, quit)
end
local function wheel(o)
    return function()
        if state ~= 'playing' then return end
        set_volume(mp.get_property_number('volume', 100) + o)
        volume_until = mp.get_time() + 2
        show()
    end
end
mp.add_forced_key_binding('WHEEL_UP', 'louder', wheel(5))
mp.add_forced_key_binding('WHEEL_DOWN', 'quieter', wheel(-5))
-- M: silent, again M: back to the volume before
local last_volume = mp.get_property_number('volume', 100)
mp.observe_property('volume', 'number', function(_, v) if v and v >= 0.5 then last_volume = v end end)
local function mute()
    if state ~= 'playing' then return end
    if mp.get_property_number('volume', 100) >= 0.5 then set_volume(0) else set_volume(last_volume >= 0.5 and last_volume or 50) end
    volume_until = mp.get_time() + 2
    show()
end
mp.add_forced_key_binding('m', 'mute', mute)
mp.add_forced_key_binding('M', 'mute2', mute)
mp.add_forced_key_binding('UP', 'louder2', wheel(5), {repeatable = true})
mp.add_forced_key_binding('DOWN', 'quieter2', wheel(-5), {repeatable = true})
mp.add_forced_key_binding('SPACE', 'pause', pause)
local function seek(o)
    return function()
        if state ~= 'playing' or duration <= 0 then return end
        mp.commandv('seek', tostring(o), 'relative')
        show()
    end
end
mp.add_forced_key_binding('LEFT', 'back', seek(-10), {repeatable = true})
mp.add_forced_key_binding('RIGHT', 'forward', seek(10), {repeatable = true})
mp.add_forced_key_binding('PLAYPAUSE', 'pause2', pause)

local first_move = true
mp.observe_property('mouse-pos', 'native', function(_, v)
    if first_move then first_move = false return end
    if dragging then follow_mouse(true) return end
    if not (v and v.hover and state == 'playing') then
        if volume_open then volume_open = false; draw() end
        return
    end
    -- the slider opens over the speaker and stays open while the mouse is on it
    local w, h, s, bar = layout()
    if w then
        local over_speaker = v.x >= bar.hl and v.y >= bar.top
        local over_slider = v.x >= bar.hl and v.y >= bar.hl_panel and v.y < bar.top
        volume_open = over_speaker or (over_slider and (volume_open or mp.get_time() <= volume_until))
    end
    show()
end)
mp.observe_property('osd-dimensions', 'native', draw)
mp.add_periodic_timer(0.5, function() if state == 'playing' then draw() end end)

-- ---------------- progress of the video ----------------
mp.register_event('start-file', function()
    cur_id, cur_path, last_error = nil, mp.get_property('path'), ''
    pos, max_pos, duration, watched = 0, 0, 0, 0
    if state ~= 'quit' and state ~= 'failed' then state = 'loading'; draw() end
end)
mp.add_hook('on_load', 5, function()
    local id = (mp.get_property('path') or ''):match('[?&]v=([%w_-]+)')
    if id and start_at[id] then
        mp.set_property('file-local-options/start', tostring(start_at[id]))
        start_at[id] = nil
    end
end)
local drops_at_start = 0
local function drops() return (mp.get_property_number('frame-drop-count', 0) or 0) + (mp.get_property_number('decoder-frame-drop-count', 0) or 0) end
-- remembered while the video plays: at its end the properties are already gone
local fps_seen, height_seen = 0, 0
mp.observe_property('container-fps', 'number', function(_, v) if v and v > 0 then fps_seen = v end end)
mp.observe_property('height', 'number', function(_, v) if v and v > 0 then height_seen = v end end)
local function log_frames()
    log_line('FRAMES', cur_id, num(math.max(0, drops() - drops_at_start)), string.format('%.2f', fps_seen), num(height_seen))
end
mp.register_event('file-loaded', function()
    drops_at_start = drops()
    loaded_any = true
    fps_seen, height_seen = mp.get_property_number('container-fps', 0) or 0, mp.get_property_number('height', 0) or 0
    cur_id = cur_path and cur_path:match('[?&]v=([%w_-]+)')
    duration = mp.get_property_number('duration', 0) or 0
    if cur_id then log_line('START', cur_id) end
end)
mp.register_event('playback-restart', function()
    if state == 'loading' then state = 'playing'; visible_until = mp.get_time() + 3; draw() end
end)
mp.observe_property('time-pos', 'number', function(_, v)
    if not v or not cur_id then return end
    local d = v - pos
    if d > 0 and d < 2 then watched = watched + d end      -- skipped time does not count
    pos = v
    if v > max_pos then max_pos = v end
end)
mp.observe_property('duration', 'number', function(_, v) if v and v > 0 then duration = v end end)
mp.add_periodic_timer(30, function()
    if cur_id and state == 'playing' and not mp.get_property_bool('pause') then
        log_frames()
        log_line('POSITION', cur_id, num(pos), num(max_pos), num(duration), num(watched))
    end
end)
-- why yt-dlp could not get the video, from its error message (mpv passes it on from the ytdl hook)
last_error = ''
signin, signin_age = mp.get_opt('player-signin'), mp.get_opt('player-signin-age') == 'yes'
signin_tried, signin_used = {}, false
-- mpv would end right after the last video failed, before it can be tried again with the sign-in: with a sign-in it stays,
-- and closes once nothing plays for a moment
if signin then
    mp.set_property('idle', 'yes')
    mp.observe_property('idle-active', 'bool', function(_, idle)
        if idle and state ~= 'failed' and state ~= 'quit' then
            mp.add_timeout(0.5, function() if mp.get_property_bool('idle-active') and state ~= 'failed' and state ~= 'quit' then quit() end end)
        end
    end)
end
mp.enable_messages('error')
mp.register_event('log-message', function(m)
    if m.prefix == 'ytdl_hook' and m.text:find('ERROR') then last_error = m.text end
end)
function why_of(t)
    t = (t or ''):lower()
    local function has(...) for _, k in ipairs({...}) do if t:find(k, 1, true) then return true end end return false end
    if has('not a bot') then return 'bot'
    elseif has('cookies database', 'failed to load cookies', 'cookies file', 'cookie file') then return 'signin'
    elseif has('private video') then return 'private'
    elseif has('confirm your age', 'age-restricted', 'inappropriate for some users') then return 'age'
    elseif has('premieres', 'live event will begin', 'upcoming') then return 'upcoming'
    elseif has('your country', 'geo restrict', 'geo-restrict') then return 'country'
    elseif has('unavailable', 'removed', 'terminated', 'does not exist', 'no longer available') then return 'removed'
    elseif has('unable to download', 'getaddrinfo', 'timed out', 'connection', 'resolve', 'network') then return 'network'
    end
    return 'other'
end
mp.register_event('end-file', function(ev)
    if cur_id then
        log_frames()
        log_line('END', cur_id, num(pos), num(max_pos), num(duration), num(watched), ev.reason or '?')
    elseif ev.reason == 'error' then
        local reason = why_of(last_error)
        local wants_signin = reason == 'bot' or reason == 'signin' or (reason == 'age' and signin_age)
        -- YouTube wants a signed-in user: the same video once more with the YouTube sign-in, and so every next one
        if signin and cur_path and not signin_tried[cur_path] and wants_signin and reason ~= 'signin' then
            signin_tried[cur_path] = true
            log_line('SIGNIN', cur_path, reason)
            if not signin_used then mp.commandv('change-list', 'ytdl-raw-options', 'append', 'cookies=' .. signin); signin_used = true end
            for i = 0, (mp.get_property_number('playlist-count', 0) or 0) - 1 do
                if mp.get_property_number('playlist/' .. i .. '/id') == ev.playlist_entry_id then
                    mp.commandv('playlist-play-index', tostring(i)); cur_id = nil; return
                end
            end
        end
        log_line('ERROR', tostring(cur_path), reason)
        -- the clicked video did not load: another one would surprise the user. When the sign-in would help, close at once:
        -- the window of SimpleTube explains it and offers the sign-in. Otherwise say why, stop the queue, close after a while or a click.
        if not loaded_any and state ~= 'quit' and wants_signin then
            quit()
        elseif not loaded_any and state ~= 'quit' then
            state, failed_reason = 'failed', reason
            mp.set_property('idle', 'yes'); mp.command('stop')
            draw()
            mp.add_timeout(12, quit)
        end
    end
    cur_id = nil
end)
draw()
