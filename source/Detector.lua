-- DNF retry indicator. A frame is the rightmost quarter of a 1920x1080
-- normalized window capture, 480 x 270 in RGBA. No full frames go to disk.
local ffi = require('ffi')
local W,H = 480,270
local floor,abs,min,max = math.floor,math.abs,math.min,math.max
local gold=ffi.new('int[271]')
local title=ffi.new('int[271]')
local function isgold(r,g,b)
    return r>=140 and g>=96 and r>=g-13 and r-b>=44 and g-b>=19
end
local function islight(r,g,b)
    return b>=173 and g>=110 and r>=83 and b>=r-8 and b>=g-10
end
local function neutral(r,g,b)
    return r>=92 and g>=90 and b>=85 and max(r,g,b)-min(r,g,b)<=31
end
local function classify(p)
    local gg,tt=0,0
    for y=0,269 do
        if y>=14 then
            for x=68,474 do
                local i=(y*W+x)*4
                local r,g,b=p[i],p[i+1],p[i+2]
                if isgold(r,g,b) then gg=gg+1 end
                if y<135 and islight(r,g,b) then tt=tt+1 end
            end
        end
        gold[y+1],title[y+1]=gg,tt
    end
    if gg<220 or tt<100 then return 'outside','no menu' end
    -- Locate the two parallel gold text rows with a bright, separated heading.
    local peak,cy,dy=0,0,0
    for d=27,54 do
        local q=floor(d*.31)
        for y=max(90,2*d+q+14),min(232,H-2-d-q) do
            local a=gold[y+q+1]-gold[y-q]
            local b=gold[y+d+q+1]-gold[y+d-q]
            local hy=y-2*d-3
            local t=title[hy+q+1]-title[hy-q]
            if min(a,b,t)>d*d*.055 then
                local between=gold[y+d-q]-gold[y+q+1]
                local score=(2*min(a,b)+min(t,a)+min(a,b,t))-4*between
                     -abs(a-b)*.35-abs(y-167)*1.3-abs(d-43)*3.3
                if score>peak then peak,cy,dy=score,y,d end
            end
        end
    end
    if peak==0 then return 'outside','layout' end
    local function band(y,half,typ,left,right)
        local lo,hi,n,other=480,0,0,0
        for yy=max(0,y-half),min(H-1,y+half) do
            for x=max(0,left),min(479,right) do
                local j=(yy*W+x)*4
                local r,g,b=p[j],p[j+1],p[j+2]
                if (typ==1 and isgold(r,g,b)) or (typ==2 and islight(r,g,b)) or (typ==3 and neutral(r,g,b)) then
                    n=n+1
                    if x<lo then lo=x end
                    if x>hi then hi=x end
                end
                if typ==3 and isgold(r,g,b) then other=other+1 end
            end
        end
        return n,lo,hi,other
    end
    local q=floor(dy*.35)
    local a,l1,h1=band(cy,q,1,78,468)
    local b,l2,h2=band(cy+dy,q,1,78,468)
    local cx=floor((l1+l2+h1+h2)/4+.5)
    if abs(l1-l2)>dy*.85 or abs(h1-h2)>dy*.85 or h1-l1<dy*2.5 or h1-l1>dy*5.6 or
       h2-l2<dy*2.6 or h2-l2>dy*5.9 or abs(cx-300)>100 or min(a,b)<.29*max(a,b) then
        return 'outside','gold rows'
    end
    local heading=cy-2*dy-3
    local t,lt,ht=band(heading,q,2,cx-floor(2.4*dy),cx+floor(dy*1.85))
    if t<dy*dy*.083 or ht-lt<1.35*dy or ht-lt>3.7*dy or abs((ht+lt)/2-cx+dy*.44)>.62*dy then
        return 'outside','heading'
    end
    local y10=cy-dy
    local n,l,h,g=band(y10,q,3,cx-floor(dy*1.60),cx+floor(dy*1.60))
    local n1=band(y10,q,3,cx-floor(dy*1.45),cx)
    local n2=band(y10,q,3,cx+floor(dy*.27),cx+floor(dy*1.48))
    local k=(a+b)*.5
    local stats=string.format('y=%d step=%d x=%d F10=%d/%d gray=%d+%d gold11/12=%d/%d title=%d',y10,dy,cx,n,g,n1,n2,a,b,t)
    if g>=k*.14 then return 'ready',stats end
    if g<=k*.051 and n>=k*.13 and n<=k*1.96 and n1>=k*.080 and n2>=k*.022 and h-l>=dy*1.55 then
        return 'disabled',stats
    end
    return 'uncertain',stats
end

local function advance(st,kind,now,delay,period)
    if st.prev and (now<st.prev or now-st.prev>1.55) then st.first=nil; st.due=nil end
    st.prev=now
    if kind~='disabled' then
        st.first=nil; st.due=nil; st.alarm=false
        return kind,false,0
    end
    if not st.first then st.first=now; st.due=now+delay end
    local elapsed=now-st.first
    st.alarm=elapsed>=delay
    local ring=st.alarm and now>=st.due
    if ring then st.due=st.due+period; if st.due<=now then st.due=now+period end end
    return st.alarm and 'alarm' or 'countdown',ring,elapsed
end


-- Sparse foreground/background contrast for the three lines of the shop notice.
-- Coordinates are offsets only. Source images and player information are not stored.
local points={
    {43,-42,56,-44,-14,-50,37,-51,58,-44,16,-51,7,-44,-19,-50,-13,-54,-48,-49,37,-53,-43,-54,-17,-44,-18,-53,44,-43,-33,-53,40,-45,-4,-46,-5,-46,-37,-54,-3,-50,39,-45,-17,-46,36,-42,23,-54,35,-49,51,-46,38,-49,51,-43,-17,-53,45,-51,-42,-50,-13,-42,-38,-54,-58,-47,56,-51,10,-50,58,-52,7,-51,-5,-44},
    {32,-43,-45,-45,4,-41,-1,-53,19,-42,-16,-43,-59,-42,-29,-52,-25,-41,-21,-52,-42,-42,-28,-53,-38,-42,33,-41,5,-44,12,-55,-45,-52,-25,-42,-30,-46,46,-42,-44,-46,4,-51,-26,-48,-27,-49,-30,-55,11,-53,-21,-54,-26,-44,28,-55,-27,-48,-43,-52,33,-51,-38,-41,-11,-44,-21,-47,11,-55,-46,-44,-51,-54,-32,-47,-52,-54},
    {74,-27,10,-24,72,-23,-19,-32,15,-31,44,-30,64,-22,-77,-22,30,-32,59,-34,-75,-34,1,-29,68,-31,-23,-27,-53,-32,56,-23,58,-23,25,-34,-28,-26,78,-31,-62,-27,-78,-28,35,-33,15,-32,60,-30,5,-24,5,-25,-9,-24,-27,-31,-34,-32,44,-24,64,-28,-36,-25,44,-23,-42,-34,62,-23,25,-33,-57,-24,20,-31,21,-30},
    {-50,-27,11,-26,-64,-21,-44,-35,4,-22,-31,-35,-20,-24,-14,-23,-11,-21,11,-35,18,-22,-72,-32,-13,-33,11,-22,-12,-26,66,-26,-26,-24,-50,-31,-50,-32,-59,-21,-65,-29,61,-27,-9,-35,-13,-26,65,-26,19,-21,66,-24,-14,-25,-13,-23,52,-32,-17,-21,8,-26,47,-30,18,-32,14,-29,76,-25,-63,-30,-60,-23,-14,-28,-14,-32},
    {-57,-13,22,-8,-40,-4,12,-9,39,-3,-46,-14,46,-10,-41,-1,-41,-7,-29,-3,-30,-3,-45,-5,-52,-12,12,-3,46,-12,-4,-9,-59,-1,36,-6,7,-10,16,-12,-23,-11,16,-4,-52,-5,51,-3,-38,-3,-7,-5,12,-12,-56,-8,54,-13,-44,-10,9,-14,50,-11,51,-13,-7,-4,-7,-3,36,-9,7,-12,-41,-9,11,-13,13,-2},
    {-19,-2,5,-5,-14,-1,3,-10,-57,-5,44,0,53,-1,41,-12,4,-14,54,-7,-20,-8,33,-1,20,-2,5,-4,-55,-5,44,-1,-55,-4,41,-2,-4,0,38,-10,3,-3,1,-14,-14,-12,38,-6,-59,-6,14,-14,42,-13,44,-13,-20,-5,-48,0,44,-14,5,-8,5,0,10,-12,-17,-12,2,-9,55,-7,56,-8,53,-7,54,-8},
}

local function shop(p)
    local function pix(x,y)
        return (floor(y+.5)*480+floor(x+.5))*4
    end
    local function blue(x,y)
        local i=pix(x,y)
        return p[i+2]>=79 and p[i+2]>p[i]+29 and p[i+2]>p[i+1]+14
    end
    local function sample(a,cx,cy,s)
        local n=0
        for j=1,80,2 do
            local i=pix(cx+a[j]*s,cy+a[j+1]*s)
            n=n+p[i]
        end
        return n
    end
    local function at(cx,cy,s)
        if not blue(cx-29*s,cy+51*s) or not blue(cx+29*s,cy+51*s) then return false end
        if not blue(cx-44*s,cy-93*s) or not blue(cx+44*s,cy-93*s) then return false end
        if p[pix(cx-91*s,cy-26*s)]>91 or p[pix(cx+91*s,cy-26*s)]>91 then return false end
        local score=0
        for j=1,5,2 do
            local a=sample(points[j],cx,cy,s)
            if a<40*97 then return false end
            local dif=a-sample(points[j+1],cx,cy,s)
            if dif<40*35 then return false end
            score=score+dif
        end
        return score>=120*57
    end
    if at(240,135,1) then return true end
    for k=0,64 do
        local s=1+(k%2==0 and k or -k-1)*.005
        if (blue(240-29*s,135+51*s) or blue(240+29*s,135+51*s)) and
           (blue(240+44*s,135-93*s) or blue(240-44*s,135-93*s)) then
            for dy=-5,5 do for dx=-3,3 do if at(240+dx,135+dy,s) then return true end end end
        end
    end
    return false
end
-- Both causes share one playback schedule. The F10 timer continues independently.
local function decide(st,kind,hasShop,now,delay,period)
    local stale=st.prev and (now<st.prev or now-st.prev>1.55)
    local k,_,elapsed=advance(st,kind,now,delay,period)
    if stale then st.nextSound=nil end
    local why=hasShop and 'shop' or (k=='alarm' and 'disabled' or nil)
    local ring=false
    if why then
        if not st.nextSound or now+.016>=st.nextSound then
            ring=true
            st.nextSound=(st.nextSound or now)+period
            if st.nextSound<=now then st.nextSound=now+period end
        end
    else st.nextSound=nil end
    st.playing=why~=nil
    return hasShop and 'shop' or k,ring,elapsed,why
end
