-- Windows x64, OBS Studio 31.1+ / OBS LuaJIT. OBS source and local audio only.
local o=obslua
local dir=script_path()
local cfgPath=dir..'config.json'
local statePath=dir..'status.json'
local lib=ffi.load('obs')
ffi.cdef[[
void *obs_get_source_by_name(const char*);
void obs_source_release(void*);
void obs_source_inc_showing(void*);
void obs_source_dec_showing(void*);
bool obs_source_removed(void*);
uint32_t obs_source_get_width(void*);
uint32_t obs_source_get_height(void*);
const char *obs_source_get_unversioned_id(void*);
void obs_enter_graphics(void);
void obs_leave_graphics(void);
void *gs_texrender_create(int,int);
void *gs_stagesurface_create(uint32_t,uint32_t,int);
void *gs_texrender_get_texture(void*);
bool gs_texrender_begin(void*,uint32_t,uint32_t);
bool gs_stagesurface_map(void*,uint8_t**,uint32_t*);
void gs_texrender_reset(void*);
void gs_texrender_end(void*);
void gs_texrender_destroy(void*);
void gs_stagesurface_unmap(void*);
void gs_stagesurface_destroy(void*);
void gs_stage_texture(void*,void*);
void gs_clear(uint32_t,const float*,float,uint8_t);
void gs_ortho(float,float,float,float,float,float);
void gs_blend_state_push(void);
void gs_blend_state_pop(void);
void gs_blend_function(int,int);
void obs_source_video_render(void*);
uint64_t os_gettime_ns(void);
]]
local pp=ffi.new('uint8_t *[1]')
local pitch=ffi.new('uint32_t[1]')
local rgba=ffi.new('uint8_t[?]',W*H*4)
local clear=ffi.new('float[4]')
local T,S,src
local bit=require('bit')
local name,delay,repeatSec,level,wav='',5,1,0,''
local W0,H0,mode,stats=0,0,'init',''
local test,confKey,lastWrite,lastLog,clock=nil,'',-10,'',{}
local lastBeep,beeps,lastStatus,lastTick=0,0,'',0
local function time() return tonumber(lib.os_gettime_ns())/1e9 end
local function log(str) o.script_log(o.LOG_INFO, '[RetryWatch] '..str) end
local function dropSource()
    if src~=nil then lib.obs_source_dec_showing(src);lib.obs_source_release(src);src=nil end
    W0,H0=0,0
end
local function render(center)
    if T==nil then T=lib.gs_texrender_create(3,0) end
    if S==nil then S=lib.gs_stagesurface_create(W,H,3) end
    if T==nil or S==nil then return false end
    lib.gs_texrender_reset(T)
    if not lib.gs_texrender_begin(T,W,H) then return false end
    lib.gs_clear(1,clear,0,0)
    local cropW=math.min(W0,H0*16/9)
    if center then
        lib.gs_ortho(W0/2-cropW*.125,W0/2+cropW*.125,H0*.375,H0*.625,-100.0,100.0)
    else
        lib.gs_ortho(W0-cropW*.25,W0,0,H0*.25,-100.0,100.0)
    end
    lib.gs_blend_state_push()
    lib.gs_blend_function(1,0)
    lib.obs_source_video_render(src)
    lib.gs_blend_state_pop()
    lib.gs_texrender_end(T)
    local texture=lib.gs_texrender_get_texture(T)
    if texture==nil then return false end
    lib.gs_stage_texture(S,texture)
    if not lib.gs_stagesurface_map(S,pp,pitch) then return false end
    local stride=tonumber(pitch[0])
    local good=stride>=W*4 and pp[0]~=nil
    if good then
        if stride==W*4 then ffi.copy(rgba,pp[0],W*4*H)
        else for y=0,H-1 do ffi.copy(rgba+y*W*4,pp[0]+y*stride,W*4) end end
    end
    lib.gs_stagesurface_unmap(S)
    return good
end
local function readFrame()
    if src~=nil and lib.obs_source_removed(src) then dropSource() end
    if src==nil then
        local tmp=lib.obs_get_source_by_name(name)
        if tmp==nil then return 'missing','source not found' end
        if ffi.string(lib.obs_source_get_unversioned_id(tmp))~='window_capture' then lib.obs_source_release(tmp);return 'missing','not a window capture' end
        src=tmp;lib.obs_source_inc_showing(src)
    end
    local w,h=tonumber(lib.obs_source_get_width(src)),tonumber(lib.obs_source_get_height(src))
    if w~=W0 or h~=H0 then clock={} end
    W0,H0=w,h
    if w<500 or h<300 then return 'lost','no dimensions' end
    lib.obs_enter_graphics()
    local ok,got=pcall(render)
    lib.obs_leave_graphics()
    if not ok then error(got) end
    if not got then return 'lost','readback unavailable' end
    local lit=0
    for n=0,W*H-1,137 do
        local i=n*4
        if rgba[i+3]>20 and (rgba[i]>10 or rgba[i+1]>10 or rgba[i+2]>10) then lit=lit+1 end
    end
    local kind,detail='lost','blank corner'
    if lit>=4 then kind,detail=classify(rgba) end
    lib.obs_enter_graphics()
    local ok2,got2=pcall(render,true)
    lib.obs_leave_graphics()
    if not ok2 then error(got2) end
    if not got2 then return 'lost','center unavailable',false end
    return kind,detail,shop(rgba)
end
-- Output one short PCM buffer to the user's default playback device.
-- No OBS mixer input and no change to the volume of any Windows device.
local mm=ffi.load('winmm')
ffi.cdef[[
typedef struct rw_wave_hdr {
 char *data; uint32_t length; uint32_t recorded; uintptr_t user;
 uint32_t flags; uint32_t loops; void *next; uintptr_t reserved;
} rw_wave_hdr;
uint32_t waveOutOpen(void **,uint32_t,const void *,uintptr_t,uintptr_t,uint32_t);
uint32_t waveOutPrepareHeader(void *,rw_wave_hdr *,uint32_t);
uint32_t waveOutWrite(void *,rw_wave_hdr *,uint32_t);
uint32_t waveOutReset(void *);
uint32_t waveOutUnprepareHeader(void *,rw_wave_hdr *,uint32_t);
uint32_t waveOutClose(void *);
]]
local hd=ffi.new('void *[1]')
local wh=ffi.new('rw_wave_hdr[1]')
local hs=ffi.sizeof(wh)
local pcm,prepared
local function stopAudio()
    if hd[0]~=nil then
        mm.waveOutReset(hd[0])
        if prepared then
            if mm.waveOutUnprepareHeader(hd[0],wh,hs)~=0 then return end
            prepared=false
        end
        if mm.waveOutClose(hd[0])==0 then hd[0]=nil;pcm=nil end
    end
end
local function opened(rc,what)
    if rc~=0 then stopAudio(); error(what..' ('..rc..')') end
end
local function openAudio()
    local f=io.open(wav,'rb')
    if not f then error('chord.wav missing') end
    local bytes=f:read(2048000); f:close()
    if not bytes or bytes:sub(1,4)~='RIFF' or bytes:sub(9,12)~='WAVE' then error('WAV header') end
    local function u32(n)
        local a,b,c,d=bytes:byte(n,n+3)
        return a+256*b+65536*c+16777216*d
    end
    local pos,fmt,samples,len=13
    while pos+7<=#bytes do
        local code=bytes:sub(pos,pos+3)
        local n=u32(pos+4)
        if pos+7+n>#bytes then break end
        if code=='fmt ' and n>=16 then fmt=bytes:sub(pos+8,pos+23) end
        if code=='data' then samples=pos+8;len=n end
        pos=pos+8+n+n%2
    end
    if not fmt or not samples or len<2 or len%2~=0 or fmt:byte(1)~=1 or fmt:byte(2)~=0 or fmt:byte(15)~=16 then error('Expected 16-bit PCM chord.wav') end
    local format=ffi.new('uint8_t[18]')
    ffi.copy(format,fmt,16)
    pcm=ffi.new('int16_t[?]',len/2)
    ffi.copy(pcm,bytes:sub(samples,samples+len-1),len)
    if level<0 then
        local gain=10^(level/20)
        for i=0,len/2-1 do pcm[i]=floor(pcm[i]*gain+.5) end
    end
    ffi.fill(wh,hs)
    wh[0].data=ffi.cast('char *',pcm)
    wh[0].length=len
    opened(mm.waveOutOpen(hd,0xffffffff,format,0,0,0),'waveOutOpen')
    opened(mm.waveOutPrepareHeader(hd[0],wh,hs),'waveOutPrepareHeader')
    prepared=true
end
local function chime(now,why)
    if hd[0]==nil then openAudio()
    elseif bit.band(wh[0].flags,16)~=0 then opened(mm.waveOutReset(hd[0]),'waveOutReset') end
    opened(mm.waveOutWrite(hd[0],wh,hs),'waveOutWrite')
    beeps=beeps+1; lastBeep=now
    if beeps<=10 or why=='test' or beeps%60==0 or now-(clock.first or now)<delay+4 then
        log(string.format('local play %s #%d volume=%ddB elapsed=%.3f',why,beeps,level,now-(clock.first or now)))
    end
end

local function status(now,kind,detail,elapsed,force)
    if not force and kind==lastStatus and now-lastWrite<.95 then return end
    if kind~=lastStatus and (kind=='shop' or lastStatus=='shop' or kind=='alarm' or lastStatus=='alarm' or kind=='error' or kind=='ready' or kind=='countdown' or kind=='paused' or kind=='unloaded') then
        log(string.format('%s -> %s %s',lastStatus,kind,detail))
    end
    lastStatus=kind; lastWrite=now
    local d=o.obs_data_create()
    o.obs_data_set_string(d,'state',kind)
    o.obs_data_set_string(d,'detail',detail)
    o.obs_data_set_string(d,'source',name)
    o.obs_data_set_string(d,'version','1.2')
    o.obs_data_set_int(d,'width',W0);o.obs_data_set_int(d,'height',H0)
    o.obs_data_set_int(d,'beeps',beeps)
    o.obs_data_set_int(d,'seconds',floor(elapsed or 0))
    o.obs_data_set_int(d,'delay',delay)
    o.obs_data_set_int(d,'repeat',repeatSec)
    o.obs_data_set_int(d,'db',level)
    if hd[0]~=nil then o.obs_data_set_int(d,'audio',tonumber(wh[0].flags)) end
    o.obs_data_save_json(d,statePath);o.obs_data_release(d)
end
local function config()
    local d=o.obs_data_create_from_json_file(cfgPath)
    if not d then return false,false end
    local en=o.obs_data_get_bool(d,'enabled')
    local n=o.obs_data_get_string(d,'source')
    local wait=min(60,max(1,o.obs_data_get_int(d,'delay')))
    local rep=min(60,max(1,o.obs_data_get_int(d,'repeat')))
    local db=min(0,max(-30,o.obs_data_get_int(d,'db')))
    local f=o.obs_data_get_string(d,'sound')
    local tok=o.obs_data_get_string(d,'test')
    local doTest=test~=nil and test~=tok and tok~=''
    test=tok
    o.obs_data_release(d)
    local key=n..'/'..wait..'/'..rep..'/'..db..'/'..f
    if key~=confKey then
        if n~=name then dropSource() end
        stopAudio();clock={};confKey=key
        name,delay,repeatSec,level,wav=n,wait,rep,db,f
    end
    return en,doTest
end
local function check()
    local now=time()
    if now-lastTick<.065 then return end
    lastTick=now
    local was=clock.playing
    local enabled,try=config()
    local kind,detail,hasShop='paused','',false
    if enabled then kind,detail,hasShop=readFrame() else dropSource() end
    local k,ring,secs,why=decide(clock,kind,hasShop,now,delay,repeatSec)
    if was and not clock.playing then stopAudio() end
    if ring or (try and not clock.playing) then chime(now,why or 'test') end
    if hd[0]~=nil and now-lastBeep>2 and not clock.playing then stopAudio() end
    status(now,k,detail,secs,ring or try)
end
local function timer()
    local ok,e=pcall(check)
    if not ok then
        pcall(stopAudio);clock={}
        if lastLog~=tostring(e) then lastLog=tostring(e);o.script_log(o.LOG_ERROR,'[RetryWatch] '..lastLog) end
        pcall(status,time(),'error',tostring(e),0,false)
    end
end
function script_description()
    return '던파 재도전 알리미 · 중앙 비밀상점 안내는 즉시, 오른쪽 위 회색 재도전은 연속 5초 후 알립니다. 바탕화면에서 관리할 수 있습니다.'
end
function script_load(settings)
    log('loaded 1.2 local PCM')
    o.timer_add(timer,100)
end
function script_unload()
    o.timer_remove(timer)
    pcall(stopAudio)
    dropSource()
    lib.obs_enter_graphics()
    if S~=nil then lib.gs_stagesurface_destroy(S); S=nil end
    if T~=nil then lib.gs_texrender_destroy(T); T=nil end
    lib.obs_leave_graphics()
    pcall(status,time(),'unloaded','',0,true)
end

