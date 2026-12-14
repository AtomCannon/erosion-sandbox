/* Living world: wildlife, fish and settler tribes on top of the erosion simulation.
   Runs on the CPU from a periodic readback of the GPU state (ES.eco), and changes the
   terrain back through ES.brushAt (logging, quarrying, flattening building sites). */
(()=>{
const ES=window.ES;if(!ES||!ES.gl)return;
const gl=ES.gl,$=s=>document.querySelector(s);
const sm=(a,b,x)=>{const t=Math.min(1,Math.max(0,(x-a)/(b-a)));return t*t*(3-2*t);};
const clamp=(x,a,b)=>Math.max(a,Math.min(b,x));
const rnd=Math.random,pickR=a=>a[Math.floor(rnd()*a.length)];
const dist=(a,b,c,d)=>Math.hypot(a-c,b-d);
const esc=s=>String(s).replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));

const DAY=20;                       // simulated seconds per game day
const TECH=['Stone age','Bronze age','Iron age','Medieval','Age of sail'];
const TECH_K=[0,45,170,460,1000];
let N=0,G=0,eco=null,C=null,ore=null,fishMap=null,gameMap=null;
let tribes=[],herds=[],schools=[],chron=[],dayT=0,day=0,lastEco=-1,ecoAge=0,nextId=1,placing=null,editing=null;

/* ---------------- eco accessors (fine grid, cell coords) ---------------- */
const I=(x,z)=>(clamp(Math.round(z),0,N-1)*N+clamp(Math.round(x),0,N-1))*4;
const H=(x,z)=>eco?eco[I(x,z)]:10;
const D=(x,z)=>eco?eco[I(x,z)+1]:0;
const B=(x,z)=>eco?eco[I(x,z)+2]:0;            // vegetation on land, turbidity in water
const TOP=(x,z)=>eco?Math.floor(eco[I(x,z)+3]):3;
const COV=(x,z)=>eco?eco[I(x,z)+3]%1:0;         // snow or ice cover
const SURF=(x,z)=>H(x,z)+D(x,z);
const sea=()=>ES.P.sea;
const WX=x=>x-N/2,WY=h=>h*ES.VEX;
const inMap=(x,z,m=2)=>x>=m&&z>=m&&x<N-m&&z<N-m;

/* ---------------- coarse ecology fields (G x G, 4 m cells) ---------------- */
function blur(a,r){const g=G,t=new Float32Array(g*g),o=new Float32Array(g*g);
 for(let z=0;z<g;z++){let s=0;for(let x=-r;x<=r;x++)s+=a[z*g+clamp(x,0,g-1)];
  for(let x=0;x<g;x++){t[z*g+x]=s/(2*r+1);s+=a[z*g+clamp(x+r+1,0,g-1)]-a[z*g+clamp(x-r,0,g-1)];}}
 for(let x=0;x<g;x++){let s=0;for(let z=-r;z<=r;z++)s+=t[clamp(z,0,g-1)*g+x];
  for(let z=0;z<g;z++){o[z*g+x]=s/(2*r+1);s+=t[clamp(z+r+1,0,g-1)*g+x]-t[clamp(z-r,0,g-1)*g+x];}}
 return o;}
function buildCoarse(){
 const g=G,n=g*g,F=()=>new Float32Array(n);
 const f={h:F(),wat:F(),deep:F(),sea:F(),veg:F(),rock:F(),fert:F(),snow:F(),turb:F(),surf:F(),ore:F()};
 const sl=sea();
 for(let gz=0;gz<g;gz++)for(let gx=0;gx<g;gx++){
  const c=gz*g+gx;let h=0,w=0,dp=0,se=0,v=0,rk=0,fe=0,sn=0,tb=0,sf=-1e9,orr=0;
  for(let dz=0;dz<4;dz++)for(let dx=0;dx<4;dx++){
   const x=gx*4+dx,z=gz*4+dz,k=(z*N+x)*4;const hh=eco[k],d=eco[k+1],b=eco[k+2],a=eco[k+3],top=Math.floor(a),cov=a%1;
   h+=hh;orr+=ore[z*N+x];
   if(d>.12){w++;tb+=b;sf=Math.max(sf,hh+d);if(d>.8)dp++;if(hh<sl-.4)se++;}
   else{v+=b;if(top===0)rk++;else if(top===2)rk+=.6;if((top===1||top===3||top===4)&&b>.05)fe++;if(cov>.2)sn+=cov;}
  }
  f.h[c]=h/16;f.wat[c]=w/16;f.deep[c]=dp/16;f.sea[c]=se/16;f.veg[c]=v/16;f.rock[c]=rk/16;f.fert[c]=fe/16;f.snow[c]=sn/16;f.turb[c]=w?tb/w:0;f.surf[c]=sf;f.ore[c]=orr/16;
 }
 f.wNear=blur(f.wat,3);f.wFar=blur(f.wat,8);const fr=f.wat.map((w,i)=>Math.max(0,w-f.sea[i]));f.fresh=blur(fr,3);
 f.fishPot=blur(f.wat.map((w,i)=>w*(1-Math.min(1,f.turb[i]*3))),4);
 f.vegN=blur(f.veg,4);f.rockN=blur(f.rock,5);f.oreN=blur(f.ore,6);f.fertN=blur(f.fert,4);f.ring=blur(f.wat,5);
 const hb=blur(f.h,6);f.prom=f.h.map((h,i)=>h-hb[i]);
 C=f;
}
function animalMaps(){const g=G,fm=new Float32Array(g*g),gm=new Float32Array(g*g);
 for(const s of schools){const i=clamp(Math.floor(s.z/4),0,g-1)*g+clamp(Math.floor(s.x/4),0,g-1);fm[i]+=s.n;}
 for(const h of herds){const i=clamp(Math.floor(h.z/4),0,g-1)*g+clamp(Math.floor(h.x/4),0,g-1);gm[i]+=h.n;}
 fishMap=blur(fm,4);gameMap=blur(gm,6);}

/* ---------------- site selection ---------------- */
function siteScore(t,gx,gz,why){
 const c=C,g=G,i=gz*g+gx;
 if(c.wat[i]>.12)return -1e9;
 let ms=-1e9;for(let dz=-2;dz<=2;dz++)for(let dx=-2;dx<=2;dx++){const j=clamp(gz+dz,0,g-1)*g+clamp(gx+dx,0,g-1);ms=Math.max(ms,c.surf[j]);}
 const margin=c.h[i]-Math.max(ms,sea()+ES.P.tide+.5);
 if(margin<.8)return -1e9;
 const sx=(c.h[gz*g+Math.min(g-1,gx+1)]-c.h[gz*g+Math.max(0,gx-1)])/8,sz=(c.h[Math.min(g-1,gz+1)*g+gx]-c.h[Math.max(0,gz-1)*g+gx])/8;
 const slope=Math.hypot(sx,sz);if(slope>.4)return -1e9;
 if(c.wFar[i]<.004)return -1e9;const water=Math.min(1,c.wNear[i]*5+c.wFar[i]*2);
 const T=t.traits,fresh=Math.min(1,c.fresh[i]*5),fish=Math.min(1,c.fishPot[i]*3+(fishMap?fishMap[i]*.08:0));
 const veg=Math.min(1,c.vegN[i]*1.5),rock=Math.min(1,c.rockN[i]*3),orr=Math.min(1,c.oreN[i]*3),fert=Math.min(1,c.fertN[i]*3),game=Math.min(1,gameMap?gameMap[i]*.15:0);
 const prom=clamp(c.prom[i]/2.5,-1,1),moat=clamp((c.ring[i]-c.wat[i])*2.4,0,1),alt=clamp((c.h[i]-sea())/12,0,1);
 const def=.5*Math.max(prom,0)+.4*moat+.25*alt-.3*Math.max(-prom,0);
 const edge=Math.min(gx,gz,g-1-gx,g-1-gz);let pen=edge<3?(3-edge)*.2:0;
 for(const o of tribes){if(o===t)continue;const p=o.home||(o.band&&o.band.target);if(!p)continue;const d=dist(gx,gz,p.x/4,p.z/4);if(d<24)pen+=(24-d)/24*(2.6-1.2*T.aggression);}
 pen+=c.snow[i]*.4;
 const parts=[
  ['fresh water close by',.9*fresh+.4*water],
  ['good fishing',T.fishing*1.7*fish],
  ['fertile land for fields',T.farming*1.4*fert*(t.tech>=1||T.farming>.5?1:.5)],
  ['timber and game',.45*veg+(1-T.farming)*.4*game],
  ['stone to quarry',(T.mining*.8+T.industry*.6*(t.tech>=2?1:.3))*rock],
  ['ore in the hills',T.mining*1.2*orr*(t.tech>=1?1:.3)],
  [moat>.45?'water guarding several sides':prom>.4?'commanding high ground':'defensible ground',T.caution*1.9*def],
  ['ground high enough to stay dry in floods',.9*clamp(margin/4,0,1)],
  ['flat land to build on',.35*(1-slope/.4)]];
 let s=-pen;for(const p of parts)s+=p[1];
 if(why)why.push(...parts.filter(p=>p[1]>.22).sort((a,b)=>b[1]-a[1]).slice(0,3).map(p=>p[0]));
 return s;
}
function bestSite(t,o={}){
 let best=-1e9,bx=-1,bz=-1;const g=G;
 for(let gz=2;gz<g-2;gz++)for(let gx=2;gx<g-2;gx++){
  let s;if(o.near){const d=dist(gx,gz,o.near[0]/4,o.near[1]/4);if(o.maxD&&d>o.maxD)continue;s=siteScore(t,gx,gz)-d*.004;}else s=siteScore(t,gx,gz);
  s+=rnd()*.04;if(s>best){best=s;bx=gx;bz=gz;}}
 if(bx<0||best<-1e8)return null;const why=[];siteScore(t,bx,bz,why);
 return{x:bx*4+2,z:bz*4+2,score:best,why};}

/* ---------------- pathfinding on the coarse grid ---------------- */
function findPath(ax,az,bx,bz,boats){
 const g=G,n=g*g,s=clamp(Math.floor(az/4),0,g-1)*g+clamp(Math.floor(ax/4),0,g-1),e=clamp(Math.floor(bz/4),0,g-1)*g+clamp(Math.floor(bx/4),0,g-1);
 const cost=new Float32Array(n).fill(1e9),from=new Int32Array(n).fill(-1),heap=[[0,s]];cost[s]=0;
 const ex=e%g,ez=(e/g)|0;let it=0;
 while(heap.length&&it++<60000){
  let bi=0;for(let i=1;i<heap.length;i++)if(heap[i][0]<heap[bi][0])bi=i;const[,c]=heap[bi];heap[bi]=heap[heap.length-1];heap.pop();
  if(c===e)break;const cx=c%g,cz=(c/g)|0;
  for(let dz=-1;dz<=1;dz++)for(let dx=-1;dx<=1;dx++){if(!dx&&!dz)continue;const x=cx+dx,z=cz+dz;if(x<0||z<0||x>=g||z>=g)continue;const j=z*g+x;
   const wet=C.deep[j]>.35;if(wet&&!boats)continue;
   const step=(dx&&dz?1.41:1)*(1+Math.abs(C.h[j]-C.h[c])*.8+C.wat[j]*2+(wet?1.5:0));const nc=cost[c]+step;
   if(nc<cost[j]){cost[j]=nc;from[j]=c;heap.push([nc+Math.hypot(x-ex,z-ez),j]);}}
  if(heap.length>4000)heap.sort((a,b)=>a[0]-b[0]).length=2000;
 }
 if(from[e]<0&&e!==s)return null;
 const p=[];for(let c=e;c!==s&&c>=0;c=from[c])p.push([(c%g)*4+2,((c/g)|0)*4+2]);p.reverse();p.push([bx,bz]);return p;}
function follow(a,sp,dts){ // a.path, a.pi
 if(!a.path||a.pi>=a.path.length)return true;
 const[tx,tz]=a.path[a.pi];const d=dist(a.x,a.z,tx,tz),mv=sp*dts;
 if(d<=mv){a.x=tx;a.z=tz;a.pi++;return a.pi>=a.path.length;}
 a.x+=(tx-a.x)/d*mv;a.z+=(tz-a.z)/d*mv;a.yaw=Math.atan2(tx-a.x,tz-a.z);return false;}

/* ---------------- chronicle ---------------- */
function log(t,text){const s=ES.season();chron.unshift({when:`Year ${s.yr}, ${s.name.toLowerCase()}`,text,color:t?t.color:'#bca98d'});if(chron.length>80)chron.pop();renderChron();}
function renderChron(){const el=$('#chron');if(!el)return;el.innerHTML=chron.slice(0,40).map(c=>`<li><i style="background:${c.color}"></i><span><b>${esc(c.when)}</b> ${esc(c.text)}</span></li>`).join('')||'<li><span>Nothing has happened yet.</span></li>';}

/* ---------------- tribes ---------------- */
const ERAS={
 archaic:{label:'Archaic river nomads',tech:0,know:0,traits:{aggression:.25,caution:.2,wanderlust:.85,fishing:.9,farming:.15,mining:.1,industry:.3},names:['Reedfolk','Heron Clan','Salmon People','Willow Band','Otter Kin']},
 medieval:{label:'Medieval colonists',tech:3,know:470,traits:{aggression:.6,caution:.9,wanderlust:.05,fishing:.3,farming:.7,mining:.7,industry:.9},names:['House Varen','The Ashford Crown','Order of Greymoor','Duchy of Hale','March of Corrin']},
 bronze:{label:'Bronze age farmers',tech:1,know:60,traits:{aggression:.4,caution:.5,wanderlust:.2,fishing:.4,farming:.85,mining:.4,industry:.5},names:['Tellmen','The Barley Folk','Cairnhold','Oakhearth']}
};
const TRAITS=[['aggression','Aggression','Peaceful','Warlike'],['caution','Defense','Open','Fortified'],['wanderlust','Wanderlust','Settled','Nomadic'],['fishing','Fishing','',''],['farming','Farming','',''],['mining','Mining','',''],['industry','Building ambition','','']];
const COLORS=['#e0583f','#3f8de0','#e0b43f','#9b5fe0','#3fc28a','#e07fb4'];
const hex=c=>[parseInt(c.slice(1,3),16)/255,parseInt(c.slice(3,5),16)/255,parseInt(c.slice(5,7),16)/255];

function newTribe(o){
 const e=ERAS[o.era]||ERAS.archaic;
 const t={id:nextId++,name:o.name||pickR(e.names),era:o.era,color:o.color||COLORS[tribes.length%COLORS.length],traits:Object.assign({},e.traits,o.traits||{}),
  tech:e.tech,know:e.know,res:{food:80,wood:o.era==='medieval'?80:15,stone:o.era==='medieval'?40:0,ore:0,metal:o.era==='medieval'?14:0},
  pop:o.pop||(o.era==='medieval'?26:16),state:'arriving',home:null,band:null,army:null,walkers:[],boats:[],tension:{},war:{},weary:0,building:null,days:0,status:''};
 t.rgb=hex(t.color);
 return t;}
function addTribe(o,at){
 const t=newTribe(o);tribes.push(t);
 let target=at?{x:at[0],z:at[1],why:['you chose this spot']}:bestSite(t);
 if(!target){log(t,`${t.name} found nowhere to live on this map and turned back.`);tribes.splice(tribes.indexOf(t),1);return;}
 const start=at?[at[0],at[1]]:edgeStart(target);
 t.band={x:start[0],z:start[1],path:at?null:findPath(start[0],start[1],target.x,target.z,false),pi:0,target};
 if(!t.band.path){t.band.x=target.x;t.band.z=target.z;}
 t.state='arriving';t.status=`Travelling to a new home`;
 log(t,`${t.name} (${ERAS[t.era].label.toLowerCase()}) ${at?'appeared':'entered the land'}, looking for a place to settle.`);
 renderTribes();return t;}
function edgeStart(target){
 const E=ES.edges;let best=null,bd=1e9;
 for(let k=0;k<400;k++){const s=Math.floor(rnd()*4);if(E[s]===2)continue;const u=3+rnd()*(N-6);
  const[x,z]=[[u,3],[N-4,u],[u,N-4],[3,u]][s];if(D(x,z)>.1||H(x,z)<sea()+.5)continue;const d=dist(x,z,target.x,target.z);if(d<bd){bd=d;best=[x,z];}}
 return best||[target.x,target.z];}

function found(t,site){
 t.home={x:site.x,z:site.z,founded:ES.simT,b:[],wallR:0};t.state='settled';t.settledDay=day;
 const nomad=isNomad(t);
 t.status=nomad?'Camped':'Settled';
 place(t,nomad?'firepit':t.tech>=3?'longhouse':t.tech>=1?'longhouse':'firepit',site.x,site.z,0,true);
 if(t.era==='medieval'){for(let i=0;i<4;i++)build(t,'house',true);place(t,'banner',site.x+3,site.z+3,0,true);}
 else for(let i=0;i<Math.ceil(t.pop/5);i++)build(t,nomad?'tent':'hut',true);
 const word=nomad?'set up camp':t.era==='medieval'?'founded a colony':'settled';
 log(t,`${t.name} ${word} here because of ${listWords(site.why||[])}.`);
 spawnWalkers(t);renderTribes();}
function listWords(a){if(!a.length)return 'what they could find';return a.length===1?a[0]:a.slice(0,-1).join(', ')+' and '+a[a.length-1];}
const isNomad=t=>t.traits.wanderlust>.5&&t.tech<1;

/* buildings */
const BT={
 firepit:{t:0,c:{},hall:1},tent:{t:0,c:{},cap:5,nomad:1},hut:{t:0,c:{wood:8},cap:5},rack:{t:0,c:{wood:3}},banner:{t:0,c:{}},
 longhouse:{t:1,c:{wood:35},cap:20,hall:1,up:'firepit'},field:{t:1,c:{wood:3}},granary:{t:1,c:{wood:18}},dock:{t:1,c:{wood:12}},
 palisade:{t:1,c:{wood:50}},wtower:{t:1,c:{wood:14}},
 house:{t:2,c:{wood:14},cap:8,up:'hut'},quarry:{t:2,c:{wood:6}},mine:{t:2,c:{wood:12,stone:6}},smithy:{t:2,c:{wood:12,stone:12}},shipyard:{t:2,c:{wood:30}},
 stonehouse:{t:3,c:{stone:16,wood:4},cap:10,up:'house'},wall:{t:3,c:{stone:90},up:'palisade'},stower:{t:3,c:{stone:30},up:'wtower'},keep:{t:3,c:{stone:140,wood:30,metal:12},cap:40,hall:1,up:'longhouse'}
};
const NAMES={firepit:'fire pit',tent:'tent',hut:'hut',rack:'fish-drying rack',longhouse:'longhouse',field:'field',granary:'granary',dock:'dock',palisade:'palisade',wtower:'watchtower',house:'timber house',quarry:'quarry',mine:'mine',smithy:'smithy',shipyard:'shipyard',stonehouse:'stone house',wall:'stone wall',stower:'stone tower',keep:'castle keep',banner:'banner'};
const count=(t,ty)=>t.home?t.home.b.filter(b=>b.type===ty).length:0;
const capacity=t=>t.home?t.home.b.reduce((s,b)=>s+(BT[b.type].cap||0)*(b.prog>=1?1:0),0):0;
const has=(t,ty)=>count(t,ty)>0;
const afford=(t,c)=>Object.entries(c).every(([k,v])=>t.res[k]>=v);
const pay=(t,c)=>{for(const[k,v]of Object.entries(c))t.res[k]-=v;};

function freeSpot(t,minR,maxR,sep,ok){
 const h=t.home;for(let r=minR;r<=maxR;r+=2.5){const n=Math.max(6,Math.floor(r*1.1));const off=rnd()*6.28;
  for(let i=0;i<n;i++){const a=off+i/n*6.28,x=h.x+Math.cos(a)*r,z=h.z+Math.sin(a)*r;if(!inMap(x,z,5))continue;
   if(h.b.some(b=>dist(b.x,b.z,x,z)<sep+(RAD[b.type]||3.5)))continue;if(!siteOK(x,z))continue;if(ok&&!ok(x,z))continue;return[x,z];}}
 return null;}
function siteOK(x,z){
 for(let dz=-2;dz<=2;dz+=2)for(let dx=-2;dx<=2;dx+=2)if(D(x+dx,z+dz)>.03)return false;
 const h=H(x,z);if(Math.abs(H(x+2,z)-H(x-2,z))>1.6||Math.abs(H(x,z+2)-H(x,z-2))>1.6)return false;
 let ms=sea()+ES.P.tide+.3;for(let k=0;k<12;k++){const a=k/12*6.28,px=x+Math.cos(a)*6,pz=z+Math.sin(a)*6;if(D(px,pz)>.05)ms=Math.max(ms,SURF(px,pz));}
 return h-ms>.7;}
function place(t,type,x,z,yaw,done){
 const b={type,x,z,yaw:yaw??rnd()*6.28,prog:done?1:0,hp:1,h0:H(x,z)};t.home.b.push(b);
 if(type!=='field'&&type!=='dock'&&type!=='banner'&&type!=='palisade'&&type!=='wall')ES.brushAt(2,.7,0,x,z,type==='keep'?7:3.5);
 if(type==='field'||type==='hut'||type==='house'||type==='longhouse'||type==='keep')ES.brushAt(7,1,0,x,z,type==='field'?7:4);
 return b;}
function build(t,type,instant){
 const h=t.home,bt=BT[type];let pos=null,yaw;
 const R=settleR(t);
 if(bt.up){const old=h.b.find(b=>b.type===bt.up&&b.prog>=1);
  if(old){if(type==='wall'||type==='keep'){}else{old.type=type;old.prog=instant?1:0;old.hp=1;return old;}}}
 if(type==='longhouse'||type==='keep'){const hall=h.b.find(b=>BT[b.type].hall);if(hall){hall.type=type;hall.prog=instant?1:0;hall.hp=1;ES.brushAt(2,.7,0,hall.x,hall.z,type==='keep'?7:4);return hall;}pos=[h.x,h.z];}
 else if(type==='palisade'||type==='wall'){const old=h.b.find(b=>b.type==='palisade'||b.type==='wall');h.wallR=Math.max(h.wallR,R+3);
  if(old){old.type=type;old.prog=instant?1:0;old.hp=1;return old;}pos=[h.x,h.z];yaw=0;}
 else if(type==='wtower'||type==='stower'){const k=count(t,'wtower')+count(t,'stower'),a=k*1.571+.785,r=Math.max(h.wallR,R+3);pos=[h.x+Math.cos(a)*r,h.z+Math.sin(a)*r];if(!siteOK(...pos))pos=freeSpot(t,r-2,r+3,4);}
 else if(type==='dock'||type==='shipyard')[pos,yaw]=shoreSpot(t)||[null];
 else if(type==='field')pos=freeSpot(t,R*.6+6,R+16,8,(x,z)=>{const tp=TOP(x,z);return tp===3||tp===4||tp===1;});
 else if(type==='quarry')pos=resourceSpot(t,(x,z)=>TOP(x,z)===0||TOP(x,z)===2,30);
 else if(type==='mine')pos=resourceSpot(t,(x,z)=>ore[Math.round(z)*N+Math.round(x)]>.35,38);
 else pos=freeSpot(t,5,R+10,RAD[type]||3.5);
 if(!pos)return null;
 return place(t,type,pos[0],pos[1],yaw,instant);}
function shoreSpot(t){const h=t.home;for(let r=4;r<settleR(t)+22;r+=2)for(let k=0;k<24;k++){const a=k/24*6.28,x=h.x+Math.cos(a)*r,z=h.z+Math.sin(a)*r;
 if(!inMap(x,z,6)||D(x,z)>.02||h.b.some(b=>dist(b.x,b.z,x,z)<5))continue;
 for(let q=0;q<8;q++){const b=q/8*6.28,wx=x+Math.cos(b)*4,wz=z+Math.sin(b)*4;if(D(wx,wz)>.5&&D(x+Math.cos(b)*8,z+Math.sin(b)*8)>.4)return[[x,z],Math.atan2(Math.cos(b),Math.sin(b))];}}
 return null;}
function resourceSpot(t,ok,maxR){const h=t.home;let best=null,bd=1e9;for(let k=0;k<500;k++){const a=rnd()*6.28,r=6+rnd()*maxR,x=h.x+Math.cos(a)*r,z=h.z+Math.sin(a)*r;
 if(!inMap(x,z,4)||D(x,z)>.03||!ok(x,z)||h.b.some(b=>dist(b.x,b.z,x,z)<5))continue;if(r<bd){bd=r;best=[x,z];}}return best;}
const RAD={longhouse:8,keep:10,field:8,granary:3,firepit:3,tent:2.5,hut:3,house:4,stonehouse:4.5,palisade:0,wall:0,banner:1,dock:3,shipyard:5,smithy:4,wtower:2.5,stower:3.5,rack:2,quarry:3,mine:3};
const settleR=t=>t.home?Math.max(8,Math.min(40,6+Math.sqrt(t.home.b.length)*4)):8;

/* what to build next */
function plan(t){
 const T=t.traits,h=t.home,nomad=isNomad(t),cap=capacity(t),war=Object.values(t.war).some(Boolean);
 const wish=[];const want=(ty,why)=>{if(BT[ty].t<=t.tech)wish.push([ty,why]);};
 if(nomad){if(t.pop>cap*.8)want('tent');if(T.fishing>.4&&count(t,'rack')<1+t.pop/25&&C.wNear[gi(h.x,h.z)]>.05)want('rack');return wish;}
 if(t.pop>cap*.85){if(t.tech>=3&&has(t,'house')&&t.res.stone>=16)want('stonehouse');else if(t.tech>=2&&has(t,'hut'))want('house');else want(t.tech>=2?'house':'hut');}
 if(!h.b.some(b=>BT[b.type].hall&&b.type!=='firepit')&&t.pop>12)want('longhouse');
 if(T.fishing>.35&&count(t,'rack')<1+t.pop/30)want('rack');
 if(T.fishing>.35&&!has(t,'dock'))want('dock');
 if(T.farming>.3&&count(t,'field')<Math.ceil(t.pop/9*T.farming))want('field');
 if(t.pop>28&&!has(t,'granary'))want('granary');
 if((T.caution>.35||war)&&t.pop>14){if(!has(t,'palisade')&&!has(t,'wall'))want('palisade');else if(t.tech>=3&&has(t,'palisade'))want('wall');
  const tw=count(t,'wtower')+count(t,'stower');if(tw<2+Math.round(T.caution*2))want(t.tech>=3?'stower':'wtower');else if(t.tech>=3&&has(t,'wtower'))want('stower');}
 if(t.tech>=2&&(T.mining+T.industry)>.6&&!has(t,'quarry')&&C.rockN[gi(h.x,h.z)]>.03)want('quarry');
 if(t.tech>=2&&T.mining>.4&&!has(t,'mine')&&C.oreN[gi(h.x,h.z)]>.03)want('mine');
 if(has(t,'mine')&&!has(t,'smithy'))want('smithy');
 if(t.tech>=3&&T.caution>.5&&!has(t,'keep')&&t.pop>20)want('keep');
 if(t.tech>=2&&(T.fishing>.5||C.ring[gi(h.x,h.z)]>.35||t.tech>=4)&&!has(t,'shipyard'))want('shipyard');
 return wish;}
const gi=(x,z)=>clamp(Math.floor(z/4),0,G-1)*G+clamp(Math.floor(x/4),0,G-1);

/* daily economy */
function economy(t){
 const T=t.traits,h=t.home,s=ES.season(),winter=s.si===3,grow=ES.CL.grow,R=settleR(t);
 let fishA=0,gameA=0;for(const f of schools)if(dist(f.x,f.z,h.x,h.z)<R+28)fishA+=f.n;for(const g of herds)if(dist(g.x,g.z,h.x,h.z)<R+45)gameA+=g.n;
 const i=gi(h.x,h.z),veg=C.vegN[i],rock=C.rockN[i];fishA+=C.fishPot[i]*18*(winter?.5:1);gameA+=Math.min(1,veg*1.5)*10;
 const away=t.army?t.army.size:0,work=Math.max(0,t.pop-away)*.58;
 const sh={fish:T.fishing*(fishA>0?1:.15)*(1+.5*has(t,'dock')),hunt:(.3+.3*(1-T.farming))*(gameA>0?1:.1),farm:count(t,'field')?T.farming*1.3:0,forage:winter?.05:.25,
  wood:.3+T.industry*.3+(winter?.25:0)+(t.want&&BT[t.want].c.wood>t.res.wood?.5:0),stone:has(t,'quarry')?(T.mining*.5+T.industry*.4)+(t.want&&BT[t.want].c.stone>t.res.stone?.6:0):0,ore:has(t,'mine')?T.mining*.7:0};
 const tot=Object.values(sh).reduce((a,b)=>a+b,0)||1;const w={};for(const k in sh)w[k]=work*sh[k]/tot;
 const fish=Math.min(w.fish*.5*(winter&&COV(h.x,h.z)>.3?.6:1),fishA*.35),hunt=Math.min(w.hunt*.45,gameA*.3);
 const farm=w.farm*count(t,'field')/Math.max(1,count(t,'field'))*(s.si===1||s.si===2?.9:s.si===0?.25:0)*(1+.3*has(t,'granary'));
 const forage=w.forage*.5*(.3+veg)*grow;
 t.res.food+=fish+hunt+farm+forage;
 t.res.wood+=w.wood*.22*Math.min(1,veg*3+.15);
 t.res.stone+=w.stone*.15*Math.min(1,rock*4+.2);
 t.res.ore+=w.ore*.1;
 if(has(t,'smithy')&&t.res.ore>1){const m=Math.min(t.res.ore,.6+t.tech*.2);t.res.ore-=m;t.res.metal+=m*.8;}
 else if(t.tech>=1&&t.res.ore>2){t.res.ore-=.3;t.res.metal+=.15;}
 depleteFish(h,R+28,fish*.08);depleteGame(h,R+45,hunt*.1);
 // landscape changes from work
 if(w.wood>1&&rnd()<.6){const p=resourceSpot(t,(x,z)=>B(x,z)>.35,R+18);if(p)ES.brushAt(7,.5,0,p[0],p[1],3.5);}
 const q=h.b.find(b=>b.type==='quarry');if(q&&w.stone>.5)ES.brushAt(1,.06,0,q.x+rnd()*3-1.5,q.z+rnd()*3-1.5,3);
 const mn=h.b.find(b=>b.type==='mine');if(mn&&w.ore>.5)ES.brushAt(1,.03,0,mn.x,mn.z,2.5);
 if(s.si===0&&rnd()<.1)for(const f of h.b)if(f.type==='field')ES.brushAt(7,1,0,f.x,f.z,6);
 // consumption, people
 const eat=t.pop*(winter?.12:.1);t.res.food-=eat;
 if(winter)t.res.wood=Math.max(0,t.res.wood-t.pop*.015);
 const cap=Math.max(capacity(t),isNomad(t)?t.pop:4);
 if(t.res.food<0){t.pop*=.975;t.res.food=0;if(rnd()<.08)log(t,`${t.name} are going hungry.`);}
 else if(t.res.food>t.pop*1.5&&t.pop<cap)t.pop+=Math.max(.05,t.pop*.007);
 if(winter&&t.pop>cap*1.2)t.pop*=.996;
 t.res.food=Math.min(t.res.food,t.pop*12+60*has(t,'granary'));
 // knowledge and technology
 const div=['fish','hunt','farm','wood','stone','ore'].filter(k=>w[k]>.5).length;
 t.know+=t.pop*.012*(1+.15*div)*(1+T.industry*.6)*(t.tech>=3?.6:1);
 if(t.tech<TECH.length-1&&t.know>=TECH_K[t.tech+1]){t.tech++;log(t,`${t.name} entered the ${TECH[t.tech]}${['',': they can now farm, raise palisades and build docks',': iron tools, quarries, mines and sailing ships',': stone walls, towers and castles',': ocean-going ships'][t.tech]}.`);
  if(isNomad(t)===false&&t.traits.wanderlust>.5&&t.status==='Camped'){t.status='Settled';log(t,`${t.name} gave up the wandering life and settled for good.`);}}
}
function depleteFish(h,r,amt){for(const f of schools)if(amt>0&&dist(f.x,f.z,h.x,h.z)<r){const k=Math.min(f.n,amt);f.n-=k;amt-=k;}}
function depleteGame(h,r,amt){for(const g of herds)if(amt>0&&dist(g.x,g.z,h.x,h.z)<r){const k=Math.min(g.n,amt);g.n-=k;amt-=k;}}

function construct(t){
 const h=t.home;
 const cur=h.b.find(b=>b.prog<1);
 if(cur){cur.prog=Math.min(1,cur.prog+(.04+t.pop*.004)*(t.traits.industry+.5));if(cur.prog>=1&&['keep','wall','palisade','dock','shipyard','smithy','mine','longhouse','granary','stonehouse'].includes(cur.type)&&!(cur.type==='stonehouse'&&count(t,'stonehouse')>1))log(t,`${t.name} finished ${['palisade','wall'].includes(cur.type)?'their':'a'} ${NAMES[cur.type]}.`);return;}
 const wish=plan(t);t.want=null;
 for(const[ty]of wish){const c=BT[ty].c;if(afford(t,c)){const b=build(t,ty,false);if(b){pay(t,c);return;}}else if(!t.want)t.want=ty;}
}
function damage(t){
 const h=t.home;let lost=[];
 for(const b of h.b){if(b.type==='palisade'||b.type==='wall')continue;const d=D(b.x,b.z);const drop=b.h0-H(b.x,b.z);
  if(b.type!=='dock'&&d>.25)b.hp-=.18*Math.min(2.5,d);if(drop>1.2)b.hp-=.25;if(b.hp<=0)lost.push(b);}
 if(lost.length){h.b=h.b.filter(b=>!lost.includes(b));const names=[...new Set(lost.map(b=>NAMES[b.type]))];
  log(t,`${lost.some(b=>b.h0-H(b.x,b.z)>1.2)?'Erosion undercut':'Floodwater destroyed'} ${lost.length>1?lost.length+' buildings':'a '+names[0]} of ${t.name}.`);
  if(!h.b.some(b=>BT[b.type].hall)){if(isNomad(t)){migrate(t,'their camp was flooded');}else{const nb=bestSite(t,{near:[h.x,h.z],maxD:20});if(nb){relocate(t,nb);}}}}
}
function relocate(t,site){t.home.x=site.x;t.home.z=site.z;place(t,t.tech>=1?'longhouse':'firepit',site.x,site.z,0,false);log(t,`${t.name} are rebuilding on higher ground nearby.`);}
function migrate(t,why){
 const s=bestSite(t,{near:[t.home.x,t.home.z],maxD:40});if(!s)return;
 if(dist(s.x,s.z,t.home.x,t.home.z)<10){return;}
 t.band={x:t.home.x,z:t.home.z,path:findPath(t.home.x,t.home.z,s.x,s.z,false),pi:0,target:s};if(!t.band.path){t.band.x=s.x;t.band.z=s.z;}
 t.home=null;t.state='migrating';t.status='On the move';log(t,`${t.name} packed up camp and moved on: ${why}.`);}
function nomadCheck(t){
 if(!isNomad(t)||!t.home||day-t.settledDay<12)return;const s=ES.season();if(t.lastMove===s.yr*4+s.si)return;
 const here=siteScore(t,Math.floor(t.home.x/4),Math.floor(t.home.z/4));const nb=bestSite(t,{near:[t.home.x,t.home.z],maxD:45});
 if(nb&&nb.score>here+.35*(1.4-t.traits.wanderlust)&&dist(nb.x,nb.z,t.home.x,t.home.z)>12){t.lastMove=s.yr*4+s.si;migrate(t,`the ${s.si===0?'spring fish run':s.si===3?'winter':'season'} drew them to ${listWords(nb.why.slice(0,2))}`);}
}

/* diplomacy and war */
const key=(a,b)=>a.id<b.id?a.id+'-'+b.id:b.id+'-'+a.id;
const strength=t=>Math.max(0,t.pop-(t.army?t.army.size:0))*.35*(.5+t.traits.aggression)*(1+.45*t.tech)*(t.res.metal>10?1.25:1);
function fort(t){let f=1;if(has(t,'wall'))f=1.9;else if(has(t,'palisade'))f=1.4;if(has(t,'keep'))f*=1.5;f+=.08*(count(t,'wtower')+count(t,'stower')*1.6);return f*(1+clamp(C.prom[gi(t.home.x,t.home.z)]/3,0,.4));}
function diplomacy(){
 const live=tribes.filter(t=>t.home);const s=ES.season();
 for(let i=0;i<live.length;i++)for(let j=i+1;j<live.length;j++){const a=live[i],b=live[j],k=key(a,b);
  const d=dist(a.home.x,a.home.z,b.home.x,b.home.z),reach=settleR(a)+settleR(b)+70,prox=clamp(1-d/reach,0,1);
  const comp=Math.min(1,(C.fishPot[gi(a.home.x,a.home.z)]+C.fishPot[gi(b.home.x,b.home.z)])*.5)*prox*.01;
  let tn=(a.tension[k]||0)+prox*.012+(a.traits.aggression+b.traits.aggression)*.006*prox+comp-.003;
  tn=Math.max(0,tn);a.tension[k]=b.tension[k]=tn;
  const atWar=a.war[b.id];
  if(!atWar&&tn>1){const ag=a.traits.aggression*strength(a)>=b.traits.aggression*strength(b)?a:b,df=ag===a?b:a;
   if(ag.traits.aggression>.3&&strength(ag)>.55*strength(df)*fort(df)&&(s.si!==3||ag.traits.aggression>.8)){a.war[b.id]=b.war[a.id]=ES.simT;ag.weary=df.weary=0;
    log(ag,`${ag.name} declared war on ${df.name}, ${prox>.6?'whose lands press too close':'to take their '+(C.fishPot[gi(df.home.x,df.home.z)]>C.rockN[gi(df.home.x,df.home.z)]?'fishing grounds':'stone and timber')}.`);}}
  if(atWar){for(const[x,y]of[[a,b],[b,a]])if(!x.army&&x.pop>10&&rnd()<.06*x.traits.aggression*(s.si===3?.4:1))raid(x,y);
   if((a.weary>.35||b.weary>.35||(ES.simT-atWar)/DAY>100)&&rnd()<.05&&!a.army&&!b.army){a.war[b.id]=b.war[a.id]=0;a.tension[k]=b.tension[k]=.3;log(a,`${a.name} and ${b.name} made peace.`);}}
 }}
function raid(t,e){
 const size=Math.max(4,Math.round(t.pop*(.2+.15*t.traits.aggression)));const boats=t.tech>=2&&(has(t,'shipyard')||has(t,'dock'));
 const p=findPath(t.home.x,t.home.z,e.home.x,e.home.z,boats);if(!p)return;
 t.army={x:t.home.x,z:t.home.z,path:p,pi:0,size,target:e.id,phase:'march',timer:0,boats};
 log(t,`${t.name} sent ${size} ${t.tech>=3?'soldiers':'warriors'}${boats&&p.some(([x,z])=>C.deep[gi(x,z)]>.35)?' by boat':''} against ${e.name}.`);}
function battle(t,e){
 const a=t.army;const atk=a.size*(1+.45*t.tech)*(t.res.metal>10?1.25:1)*(.8+.4*rnd());
 const defn=e.pop*.4,def=defn*(1+.45*e.tech)*(e.res.metal>10?1.2:1)*fort(e);const r=atk/Math.max(def,.1);
 const al=Math.round(a.size*clamp(.35/r,.08,.85)),dl=Math.min(e.pop,defn*clamp(.3*r,.05,.7));
 a.size-=al;e.pop-=dl;t.weary+=al/Math.max(t.pop,1);e.weary+=dl/Math.max(e.pop,1);t.pop-=al;
 const ft=has(e,'keep')?'castle':has(e,'wall')?'stone walls':has(e,'palisade')?'palisade':'';
 if(r>1.1){for(const k in e.res){const l=e.res[k]*.35;e.res[k]-=l;t.res[k]+=l;}
  const burn=1+Math.floor(r);let n=0;for(const b of e.home.b)if(n<burn&&b.type!=='palisade'&&b.type!=='wall'&&b.type!=='keep'&&!BT[b.type].hall&&rnd()<.5){b.hp=-1;n++;}
  e.home.b=e.home.b.filter(b=>b.hp>0);
  log(t,`${t.name} overran ${e.name}${ft?' despite their '+ft:''}, losing ${al} and killing ${Math.round(dl)}. They looted supplies and burned ${n} building${n===1?'':'s'}.`);
  if(e.pop<5){log(e,`${e.name} were scattered. Survivors fled the land.`);kill(e);}}
 else log(e,`${e.name} held off ${t.name}${ft?' behind their '+ft:''}. Attackers lost ${al}, defenders ${Math.round(dl)}.`);
 a.phase='return';a.path=findPath(a.x,a.z,t.home.x,t.home.z,a.boats);a.pi=0;}
function kill(t){for(const o of tribes){delete o.war[t.id];}t.home=null;t.state='gone';t.pop=0;tribes=tribes.filter(x=>x!==t);renderTribes();}

/* ---------------- animals ---------------- */
function spawnHerd(x,z){const n=4+Math.floor(rnd()*7);herds.push({x,z,tx:x,tz:z,n,m:Array.from({length:14},()=>({ox:(rnd()-.5)*7,oz:(rnd()-.5)*7,yaw:rnd()*6.28,ph:rnd()*6}))});}
function spawnSchool(x,z){schools.push({x,z,tx:x,tz:z,n:4+Math.floor(rnd()*6),m:Array.from({length:12},()=>({ox:(rnd()-.5)*4,oz:(rnd()-.5)*4,ph:rnd()*6}))});}
function randCell(ok,tries=600){for(let k=0;k<tries;k++){const x=4+rnd()*(N-8),z=4+rnd()*(N-8);if(ok(x,z))return[x,z];}return null;}
function herdDay(g,s){
 const food=B(g.x,g.z)*(1-COV(g.x,g.z));
 if(s.si===3&&food<.2&&rnd()<.25)g.n-=1;
 if(s.si===0&&food>.3&&rnd()<.25)g.n=Math.min(14,g.n+1);
 if(rnd()<.45){let best=-1e9,bp=null;const r=s.si===3?70:45;
  for(let k=0;k<22;k++){const a=rnd()*6.28,d=rnd()*r,x=clamp(g.x+Math.cos(a)*d,4,N-5),z=clamp(g.z+Math.sin(a)*d,4,N-5);if(D(x,z)>.05)continue;
   let sc=B(x,z)*(1-COV(x,z))*1.3-Math.abs(H(x+2,z)-H(x-2,z))*.2+(s.si===3?-(H(x,z)-sea())*.02:0);
   for(let q=0;q<4;q++)if(D(x+(q-1.5)*5,z)>.1){sc+=.15;break;}
   for(const t of tribes){const p=t.home||t.band;if(p){const dd=dist(p.x,p.z,x,z);if(dd<settleR(t)+30)sc-=1.2*(1-dd/(settleR(t)+30));}}
   if(sc>best){best=sc;bp=[x,z];}}
  if(bp){g.tx=bp[0];g.tz=bp[1];}}
}
function schoolDay(f,s){
 const d=D(f.x,f.z);if(d<.25){f.n-=2;}
 if(s.si!==3)f.n=Math.min(14,f.n+f.n*.04*ES.CL.grow*(1-f.n/14));
 if(rnd()<.5){let best=-1e9,bp=null;
  for(let k=0;k<18;k++){const a=rnd()*6.28,r=rnd()*55,x=clamp(f.x+Math.cos(a)*r,3,N-4),z=clamp(f.z+Math.sin(a)*r,3,N-4),dd=D(x,z);if(dd<.5)continue;
   const fresh=H(x,z)>sea()-.3;let sc=-B(x,z)*2;
   if(s.si===0)sc+=(fresh?1.2:0)+SURF(x,z)*.05;else if(s.si===1)sc+=dd<2.5?.8:.2;else sc+=Math.min(dd,6)*.15;
   if(sc>best){best=sc;bp=[x,z];}}
  if(bp){f.tx=bp[0];f.tz=bp[1];}}
}
function moveAgent(a,sp,dts,ok){const d=dist(a.x,a.z,a.tx,a.tz);if(d<1)return;const mv=Math.min(d,sp*dts),nx=a.x+(a.tx-a.x)/d*mv,nz=a.z+(a.tz-a.z)/d*mv;
 if(ok(nx,nz)){a.x=nx;a.z=nz;a.yaw=Math.atan2(a.tx-a.x,a.tz-a.z);}else{a.tx=a.x+(rnd()-.5)*20;a.tz=a.z+(rnd()-.5)*20;}}

/* walkers: villagers going about their work */
function spawnWalkers(t){t.walkers=[];const n=Math.min(18,Math.ceil(t.pop/4));for(let i=0;i<n;i++)t.walkers.push({x:t.home.x+rnd()*4-2,z:t.home.z+rnd()*4-2,tx:t.home.x,tz:t.home.z,wait:rnd()*10});}
function jobSpot(t){const h=t.home;const b=pickR(h.b);if(rnd()<.6&&b)return[b.x+rnd()*4-2,b.z+rnd()*4-2];const a=rnd()*6.28,r=4+rnd()*settleR(t)*1.4;return[h.x+Math.cos(a)*r,h.z+Math.sin(a)*r];}

/* ---------------- daily tick ---------------- */
function dailyTick(){
 day++;const s=ES.season();
 for(const p of pending.filter(p=>p[0]<=day)){addTribe(p[1]);}pending=pending.filter(p=>p[0]>day);
 animalMaps();
 for(const g of herds)herdDay(g,s);herds=herds.filter(g=>g.n>0);
 for(const f of schools)schoolDay(f,s);schools=schools.filter(f=>f.n>.5);
 if(s.si===0&&herds.length<5&&rnd()<.1){const p=randCell((x,z)=>(x<8||z<8||x>N-9||z>N-9)&&D(x,z)<.02&&B(x,z)>.2,800);if(p)spawnHerd(...p);}
 if(schools.length<7&&rnd()<.15){const p=randCell((x,z)=>D(x,z)>1.2);if(p)spawnSchool(...p);}
 for(const t of tribes){
  t.days++;
  if(t.state==='settled'&&t.home){economy(t);construct(t);damage(t);nomadCheck(t);
   const n=Math.min(18,Math.ceil(t.pop/4));while(t.walkers.length<n)t.walkers.push({x:t.home.x,z:t.home.z,tx:t.home.x,tz:t.home.z,wait:rnd()*5});t.walkers.length=n;
   const nb=has(t,'dock')||has(t,'shipyard')?Math.min(4,1+Math.floor(t.pop/30)):0;while(t.boats.length<nb){const d=t.home.b.find(b=>b.type==='dock'||b.type==='shipyard');t.boats.push({x:d.x,z:d.z,tx:d.x,tz:d.z,yaw:0,home:d});}t.boats.length=nb;
   if(t.pop<1){log(t,`${t.name} have died out.`);kill(t);}}
  t.status=!t.home?(t.state==='migrating'?'On the move':'Travelling'):isNomad(t)?'Camped':Object.values(t.war).some(Boolean)?'At war':t.want?`Gathering for a ${NAMES[t.want]}`:'Prospering';
 }
 diplomacy();
 if(day%2===0)renderTribes();
}

/* ---------------- per-frame motion ---------------- */
function frame(dtr,dts){
 if(!ES.eco)return;
 if(ES.N!==N)return;
 eco=ES.eco;
 if(ES.ecoVer!==lastEco&&++ecoAge>3){lastEco=ES.ecoVer;ecoAge=0;buildCoarse();}
 if(dts>0){dayT+=dts;if(dayT>=DAY){dayT-=DAY;dailyTick();}}
 const d=dts;
 for(const g of herds){moveAgent(g,.45,d,(x,z)=>D(x,z)<.15);for(const m of g.m){m.ph+=dtr*(.5+rnd());}}
 for(const f of schools){moveAgent(f,.7,d,(x,z)=>D(x,z)>.3);for(const m of f.m)m.ph+=dtr*3;}
 for(const t of tribes){
  if(t.band&&(t.state==='arriving'||t.state==='migrating')){if(follow(t.band,.55,d)||!t.band.path){const site=t.band.target;t.band=null;found(t,site);}}
  if(t.home){for(const w of t.walkers){if(w.wait>0){w.wait-=d;continue;}const dd=dist(w.x,w.z,w.tx,w.tz);if(dd<.6){w.wait=4+rnd()*12;[w.tx,w.tz]=jobSpot(t);continue;}
    const mv=Math.min(dd,.35*d);const nx=w.x+(w.tx-w.x)/dd*mv,nz=w.z+(w.tz-w.z)/dd*mv;if(D(nx,nz)>.35){[w.tx,w.tz]=[t.home.x,t.home.z];continue;}w.x=nx;w.z=nz;w.yaw=Math.atan2(w.tx-w.x,w.tz-w.z);}
   for(const b of t.boats){if(dist(b.x,b.z,b.tx,b.tz)<1){const a=rnd()*6.28,r=6+rnd()*30;const x=b.home.x+Math.cos(a)*r,z=b.home.z+Math.sin(a)*r;if(D(x,z)>.6){b.tx=x;b.tz=z;}}moveAgent(b,.5,d,(x,z)=>D(x,z)>.3||dist(x,z,b.home.x,b.home.z)<6);}}
  const a=t.army;if(a){
   if(a.phase==='march'){const e=tribes.find(x=>x.id===a.target);if(!e||!e.home){a.phase='return';a.path=findPath(a.x,a.z,t.home.x,t.home.z,a.boats);a.pi=0;}
    else if(follow(a,.6,d)||dist(a.x,a.z,e.home.x,e.home.z)<settleR(e)+4){a.phase='battle';a.timer=10;}}
   else if(a.phase==='battle'){a.timer-=d;if(a.timer<=0){const e=tribes.find(x=>x.id===a.target);if(e&&e.home&&t.home)battle(t,e);else a.phase='return';}}
   else if(a.phase==='return'){if(!t.home||follow(a,.6,d)||!a.path){if(t.home)t.pop+=0;t.army=null;}}
  }
 }
}
/* the attackers are counted inside pop the whole time, and losses come off pop in battle */

/* ---------------- rendering ---------------- */
function tris(list,center){const o=[];for(let i=0;i<list.length;i+=9){const a=list.slice(i,i+3),b=list.slice(i+3,i+6),c=list.slice(i+6,i+9);
 const u=[b[0]-a[0],b[1]-a[1],b[2]-a[2]],v=[c[0]-a[0],c[1]-a[1],c[2]-a[2]];let n=[u[1]*v[2]-u[2]*v[1],u[2]*v[0]-u[0]*v[2],u[0]*v[1]-u[1]*v[0]];const l=Math.hypot(...n)||1;n=n.map(x=>x/l);
 const m=[(a[0]+b[0]+c[0])/3-center[0],(a[1]+b[1]+c[1])/3-center[1],(a[2]+b[2]+c[2])/3-center[2]];if(n[0]*m[0]+n[1]*m[1]+n[2]*m[2]<0)n=n.map(x=>-x);
 for(const p of[a,b,c])o.push(...p,...n);}return new Float32Array(o);}
const quad=(o,a,b,c,d)=>o.push(...a,...b,...c,...a,...c,...d);
function boxG(){const o=[],v=(x,y,z)=>[x-.5,y,z-.5];
 quad(o,v(0,0,0),v(0,1,0),v(0,1,1),v(0,0,1));quad(o,v(1,0,0),v(1,1,0),v(1,1,1),v(1,0,1));quad(o,v(0,0,0),v(1,0,0),v(1,0,1),v(0,0,1));
 quad(o,v(0,1,0),v(1,1,0),v(1,1,1),v(0,1,1));quad(o,v(0,0,0),v(1,0,0),v(1,1,0),v(0,1,0));quad(o,v(0,0,1),v(1,0,1),v(1,1,1),v(0,1,1));return tris(o,[0,.5,0]);}
function roofG(){const o=[];quad(o,[-.5,0,-.5],[.5,0,-.5],[.5,1,0],[-.5,1,0]);quad(o,[-.5,0,.5],[.5,0,.5],[.5,1,0],[-.5,1,0]);o.push(-.5,0,-.5,-.5,0,.5,-.5,1,0,.5,0,-.5,.5,0,.5,.5,1,0);return tris(o,[0,.3,0]);}
function coneG(s,off=0){const o=[];for(let i=0;i<s;i++){const a=i/s*6.283+off,b=(i+1)/s*6.283+off;o.push(Math.cos(a)*.5,0,Math.sin(a)*.5,0,1,0,Math.cos(b)*.5,0,Math.sin(b)*.5);}return tris(o,[0,.3,0]);}
function cylG(s){const o=[];for(let i=0;i<s;i++){const a=i/s*6.283,b=(i+1)/s*6.283,p=[Math.cos(a)*.5,Math.sin(a)*.5],q=[Math.cos(b)*.5,Math.sin(b)*.5];
 quad(o,[p[0],0,p[1]],[q[0],0,q[1]],[q[0],1,q[1]],[p[0],1,p[1]]);o.push(p[0],1,p[1],0,1,0,q[0],1,q[1]);}return tris(o,[0,.5,0]);}
const VS=ES.HDR+ES.RC+`
layout(location=0) in vec3 aV;layout(location=1) in vec3 aN;layout(location=2) in vec4 aA;layout(location=3) in vec4 aB;layout(location=4) in vec4 aC;
out vec3 vP,vNn,vCc;out float vG;
void main(){float c=cos(aA.w),s=sin(aA.w);vec3 v=aV*aB.xyz;v=vec3(c*v.x+s*v.z,v.y,-s*v.x+c*v.z);vec3 n=aN/max(aB.xyz,vec3(.001));n=vec3(c*n.x+s*n.z,n.y,-s*n.x+c*n.z);
 vP=aA.xyz+v;vNn=normalize(n);vCc=aC.rgb;vG=aB.w;gl_Position=uVP*vec4(vP,1);}`;
const FS=ES.HDR+ES.RC+`
in vec3 vP,vNn,vCc;in float vG;out vec4 o;
void main(){vec3 n=normalize(vNn);float sh=shade(vP+n*.3+vec3(0,.4,0));
 vec3 c=vCc*(vec3(1.,.92,.78)*1.1*max(dot(n,uSun),0.)*sh+vec3(.42,.55,.66)*.6*(.55+.45*n.y));c*=.82+.18*uLight;c+=vCc*(vG+uFlash*.5);o=vec4(c,1);}`;
const PR=ES.prog(VS,FS);
const MESH={};
function mk(name,geo){const vao=gl.createVertexArray();gl.bindVertexArray(vao);const b=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,b);gl.bufferData(gl.ARRAY_BUFFER,geo,gl.STATIC_DRAW);
 gl.enableVertexAttribArray(0);gl.vertexAttribPointer(0,3,gl.FLOAT,false,24,0);gl.enableVertexAttribArray(1);gl.vertexAttribPointer(1,3,gl.FLOAT,false,24,12);
 const ib=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,ib);for(let l=2;l<5;l++){gl.enableVertexAttribArray(l);gl.vertexAttribPointer(l,4,gl.FLOAT,false,48,(l-2)*16);gl.vertexAttribDivisor(l,1);}
 gl.bindVertexArray(null);MESH[name]={vao,ib,n:geo.length/6,data:new Float32Array(48*64),cnt:0};}
mk('box',boxG());mk('roof',roofG());mk('cone',coneG(9));mk('pyr',coneG(4,.785));mk('cyl',cylG(10));
function put(m,x,y,z,yaw,sx,sy,sz,c,glow=0){const M=MESH[m];if((M.cnt+1)*12>M.data.length){const nd=new Float32Array(M.data.length*2);nd.set(M.data);M.data=nd;}
 M.data.set([x,y,z,yaw,sx,sy,sz,glow,c[0],c[1],c[2],0],M.cnt*12);M.cnt++;}
const COL={wood:[.47,.32,.2],dwood:[.32,.22,.14],thatch:[.8,.68,.4],hide:[.76,.64,.47],stone:[.68,.66,.62],dstone:[.5,.48,.46],tile:[.62,.29,.21],dark:[.1,.08,.07],fire:[1,.55,.2],skin:[.85,.66,.5],metal:[.7,.72,.75],deer:[.55,.38,.24],fish:[.38,.46,.5],sail:[.92,.9,.84],ore:[.62,.36,.22]};
const K=1.3; // props scale
const TPL={
 tent:[['cone',0,0,0,3.4,3,3.4,'hide'],['cyl',0,2.6,0,.15,.9,.15,'dwood']],
 hut:[['cyl',0,0,0,3.2,1.5,3.2,'wood'],['cone',0,1.5,0,4,1.9,4,'thatch']],
 firepit:[['cyl',0,0,0,1.6,.25,1.6,'dstone'],['cone',0,.25,0,.8,.9,.8,'fire',1.2]],
 rack:[['box',-1.2,0,0,.2,1.6,.2,'dwood'],['box',1.2,0,0,.2,1.6,.2,'dwood'],['box',0,1.4,0,2.8,.15,.15,'dwood'],['box',0,.7,0,2.2,.6,.08,'metal']],
 longhouse:[['box',0,0,0,10,2.2,4.4,'wood'],['roof',0,2.2,0,10.8,2.4,5.2,'thatch']],
 house:[['box',0,0,0,4.5,2.4,3.6,'wood'],['roof',0,2.4,0,5,1.8,4.2,'thatch']],
 stonehouse:[['box',0,0,0,5,3,4,'stone'],['roof',0,3,0,5.5,2,4.6,'tile']],
 granary:[['cyl',0,.5,0,3,2.4,3,'wood'],['cone',0,2.9,0,3.6,1.6,3.6,'thatch'],['cyl',0,0,0,2,.5,2,'dwood']],
 wtower:[['box',0,0,0,2.6,6,2.6,'wood'],['pyr',0,6,0,3.6,2,3.6,'thatch']],
 stower:[['cyl',0,0,0,4,9,4,'stone'],['cone',0,9,0,4.8,3,4.8,'tile']],
 keep:[['box',0,0,0,10,11,10,'stone'],['box',0,11,0,10.6,1,10.6,'dstone'],['cyl',5,0,5,3.2,14,3.2,'stone'],['cyl',-5,0,5,3.2,14,3.2,'stone'],['cyl',5,0,-5,3.2,14,3.2,'stone'],['cyl',-5,0,-5,3.2,14,3.2,'stone'],
  ['cone',5,14,5,3.8,3,3.8,'tile'],['cone',-5,14,5,3.8,3,3.8,'tile'],['cone',5,14,-5,3.8,3,3.8,'tile'],['cone',-5,14,-5,3.8,3,3.8,'tile'],['cyl',0,12,0,.25,6,.25,'dwood'],['box',1.2,16.5,0,2.2,1.4,.12,'tribe']],
 quarry:[['box',0,0,0,2,1,1.6,'dstone'],['box',1.8,0,1,1.4,.8,1.4,'stone'],['box',-1.5,0,.8,1.2,.6,1,'stone']],
 mine:[['box',0,0,0,3.2,2.6,2,'dstone'],['box',0,0,1.02,1.6,1.7,.1,'dark'],['box',0,1.7,1.1,2.2,.3,.3,'dwood']],
 smithy:[['box',0,0,0,4.5,2.6,4,'stone'],['roof',0,2.6,0,5,1.6,4.6,'tile'],['box',1.5,2.6,1,.8,2.6,.8,'dstone'],['box',-2.5,.6,0,.6,.6,.6,'fire',1]],
 shipyard:[['box',0,0,4,4,.4,9,'wood'],['box',0,.4,4,1.6,1.1,6,'dwood'],['box',-1.6,0,1,.2,3,.2,'dwood'],['box',1.6,0,1,.2,3,.2,'dwood']],
 dock:[['box',0,0,4,2.2,.3,9,'wood'],['box',.9,-1.5,7,.25,1.8,.25,'dwood'],['box',-.9,-1.5,7,.25,1.8,.25,'dwood']],
 banner:[['cyl',0,0,0,.25,7,.25,'dwood'],['box',1.1,5.6,0,2,1.3,.12,'tribe']],
};
function tpl(name,x,y,z,yaw,scale,tribeC,grow=1){const c=Math.cos(yaw),s=Math.sin(yaw);
 for(const[m,ox,oy,oz,sx,sy,sz,col,gl0]of TPL[name]){const px=(ox*c+oz*s)*scale*K,pz=(-ox*s+oz*c)*scale*K;
  put(m,x+px,y+oy*scale*K*grow,z+pz,yaw,sx*scale*K,sy*scale*K*grow,sz*scale*K,col==='tribe'?tribeC:COL[col],gl0||0);}}
function fieldColor(){const s=ES.season();return[[.46,.6,.27],[.66,.68,.3],[.86,.72,.36],[.5,.4,.28]][s.si];}

function drawWall(t){
 const h=t.home,w=h.b.find(b=>b.type==='palisade'||b.type==='wall');if(!w)return;
 const stone=w.type==='wall',R=h.wallR||settleR(t)+3,n=Math.max(14,Math.round(R*.9));
 for(let i=0;i<n;i++){if(i===0)continue; // the gate
  const a0=i/n*6.283,a1=(i+1)/n*6.283,x0=h.x+Math.cos(a0)*R,z0=h.z+Math.sin(a0)*R,x1=h.x+Math.cos(a1)*R,z1=h.z+Math.sin(a1)*R,mx=(x0+x1)/2,mz=(z0+z1)/2;
  if(D(mx,mz)>.08||!inMap(mx,mz,1))continue;
  const L=dist(x0,z0,x1,z1)+.3,yaw=Math.atan2(x1-x0,z1-z0),y=WY(Math.min(H(x0,z0),H(x1,z1),H(mx,mz)))-.3,g=w.prog;
  if(stone){put('box',WX(mx),y,WX(mz),yaw,1.6,4.5*g,L,COL.stone);put('box',WX(mx),y+4.5*g,WX(mz),yaw,1.9,.7*g,L,COL.dstone);}
  else put('box',WX(mx),y,WX(mz),yaw,.6,3*g,L,COL.wood);
 }}
function render(ru){
 if(!eco||ES.N!==N)return;
 for(const k in MESH)MESH[k].cnt=0;
 const time=performance.now()/1000;
 // ore outcrops
 for(const o of oreMarks){const y=WY(H(o[0],o[1]));put('box',WX(o[0]),y-.3,WX(o[1]),o[2],1.4,1.1,1.1,COL.ore);put('box',WX(o[0]+1),y-.3,WX(o[1]+.6),o[2]+.6,.9,.8,.9,COL.ore);}
 for(const t of tribes){
  const tc=t.rgb;
  if(t.home){for(const b of t.home.b){if(b.type==='palisade'||b.type==='wall')continue;
    if(b.type==='field'){const c=fieldColor(),y=WY(H(b.x,b.z));put('box',WX(b.x),y-.25,WX(b.z),b.yaw,12,.4,9,c);for(let r=-3;r<=3;r++)put('box',WX(b.x)+Math.sin(b.yaw)*r*1.2,y-.1,WX(b.z)+Math.cos(b.yaw)*r*1.2,b.yaw+1.5708,.35,.3,11,c.map(v=>v*.8));continue;}
    let y=WY(H(b.x,b.z));if(b.type==='dock'||b.type==='shipyard')y=Math.max(y,WY(sea()+.1));
    tpl(b.type,WX(b.x),y-.2,WX(b.z),b.yaw,1,tc,Math.max(.12,b.prog));}
   drawWall(t);
   for(const w of t.walkers)person(w.x,w.z,w.yaw||0,tc,false,t.tech,time);
   for(const b of t.boats)boat(b.x,b.z,b.yaw||0,t.tech,tc,time);}
  if(t.band){const n=Math.min(14,Math.ceil(t.pop/2));for(let i=0;i<n;i++){const a=i*2.4,r=Math.sqrt(i)*1.3;const x=t.band.x+Math.cos(a)*r,z=t.band.z+Math.sin(a)*r;
    if(D(x,z)>.3)boat(x,z,t.band.yaw||0,t.tech,tc,time);else person(x,z,t.band.yaw||0,tc,false,t.tech,time);}}
  if(t.army){const a=t.army,n=Math.min(30,a.size),fight=a.phase==='battle';for(let i=0;i<n;i++){const ang=i*2.4,r=Math.sqrt(i)*1.1;let x=a.x+Math.cos(ang)*r,z=a.z+Math.sin(ang)*r;
    if(fight){x+=Math.sin(time*7+i)*.6;z+=Math.cos(time*6+i*1.7)*.6;}
    if(D(x,z)>.35){if(i%6===0)boat(x,z,a.yaw||0,t.tech,tc,time);}else person(x,z,a.yaw||0,tc,true,t.tech,time,fight);}}
 }
 for(const g of herds)for(let i=0;i<Math.ceil(g.n);i++){const m=g.m[i%14],x=g.x+m.ox+Math.sin(m.ph*.3)*.8,z=g.z+m.oz+Math.cos(m.ph*.27)*.8;if(D(x,z)>.2)continue;deer(x,z,g.yaw||m.yaw,time+m.ph);}
 for(const f of schools){for(let i=0;i<Math.ceil(f.n);i++){const m=f.m[i%12],x=f.x+m.ox+Math.sin(m.ph*.7)*1.2,z=f.z+m.oz+Math.cos(m.ph*.6)*1.2,d=D(x,z);if(d<.25)continue;
   put('box',WX(x),WY(SURF(x,z))-Math.min(1.2,d*.7)*ES.VEX,WX(z),(f.yaw||0)+Math.sin(m.ph)*.4,.35,.2,1,COL.fish);}}
 gl.enable(gl.DEPTH_TEST);gl.disable(gl.BLEND);
 for(const k in MESH){const M=MESH[k];if(!M.cnt)continue;gl.bindBuffer(gl.ARRAY_BUFFER,M.ib);gl.bufferData(gl.ARRAY_BUFFER,M.data.subarray(0,M.cnt*12),gl.DYNAMIC_DRAW);}
 ES.use(PR,ru);
 for(const k in MESH){const M=MESH[k];if(!M.cnt)continue;gl.bindVertexArray(M.vao);gl.drawArraysInstanced(gl.TRIANGLES,0,M.n,M.cnt);}
 gl.bindVertexArray(null);
}
function person(x,z,yaw,c,soldier,tech,time,fight){const y=WY(H(x,z)),b=Math.abs(Math.sin(time*6+x))*.15;
 put('box',WX(x),y+b,WX(z),yaw,.65,1.3,.45,c);put('box',WX(x),y+1.3+b,WX(z),yaw,.42,.42,.42,COL.skin);
 if(soldier){put('box',WX(x)+Math.cos(yaw)*.45,y+b,WX(z)-Math.sin(yaw)*.45,yaw+(fight?Math.sin(time*9+z)*.6:0),.09,2.4,.09,tech>=2?COL.metal:COL.dwood);if(tech>=3)put('box',WX(x)-Math.cos(yaw)*.4,y+.5+b,WX(z)+Math.sin(yaw)*.4,yaw,.1,.8,.7,c);}}
function boat(x,z,yaw,tech,c,time){const y=WY(SURF(x,z))-.15+Math.sin(time*1.5+x)*.08;
 put('box',WX(x),y,WX(z),yaw,1.5,.6,4.4,COL.wood);put('box',WX(x),y+.55,WX(z),yaw,1.1,.1,3.6,COL.dwood);
 if(tech>=2){put('box',WX(x),y+.6,WX(z),yaw,.12,3.2,.12,COL.dwood);put('box',WX(x),y+1.2,WX(z),yaw,.08,2.2,2.2,tech>=3?c:COL.sail);}}
function deer(x,z,yaw,t){const y=WY(H(x,z)),graze=Math.sin(t*.7)>.3;
 put('box',WX(x),y+.9,WX(z),yaw,.55,.6,1.4,COL.deer);put('box',WX(x)+Math.sin(yaw)*.75,y+(graze?.5:1.35),WX(z)+Math.cos(yaw)*.75,yaw,.28,.5,.32,COL.deer);
 for(const[a,b]of[[.18,.5],[-.18,.5],[.18,-.5],[-.18,-.5]])put('box',WX(x)+Math.cos(yaw)*a+Math.sin(yaw)*b,y,WX(z)-Math.sin(yaw)*a+Math.cos(yaw)*b,yaw,.12,.95,.12,COL.deer.map(v=>v*.8));}

/* ---------------- map labels ---------------- */
const labels=new Map();
function after(){
 const box=$('#labels');const seen=new Set();
 for(const t of tribes){const p=t.home||t.band;if(!p)continue;seen.add(t.id);let el=labels.get(t.id);
  if(!el){el=document.createElement('div');el.className='lab';el.onclick=()=>{ES.showTab('tribes');openTribe(t.id);};box.appendChild(el);labels.set(t.id,el);}
  const top=t.home&&has(t,'keep')?22:12;const[sx,sy]=ES.project(WX(p.x),WY(H(p.x,p.z))+top,WX(p.z));
  el.style.left=sx+'px';el.style.top=sy+'px';el.classList.toggle('war',Object.values(t.war).some(Boolean));
  const txt=`<span style="color:${t.color}">●</span> ${esc(t.name)}<small>${TECH[t.tech]} · ${Math.round(t.pop)} people</small>`;if(el._t!==txt){el.innerHTML=txt;el._t=txt;}}
 for(const[id,el]of labels)if(!seen.has(id)){el.remove();labels.delete(id);}
}

/* ---------------- tribes panel ---------------- */
function panel(){
 $('#tabTribes').innerHTML=`
 <p class="sub" style="margin:10px 0 0">Tribes pick their homes by weighing water, food, stone, ore, defense and flood risk. Their choices follow their personality.</p>
 <div class="row"><button class="btn pri" id="tAdd" style="flex:1">Add a tribe</button><button class="btn" id="tClear">Remove all</button></div>
 <form id="tForm" hidden></form>
 <div id="tList"></div>
 <h2>Chronicle</h2><ul id="chron"></ul>`;
 $('#tAdd').onclick=()=>openForm(null);
 $('#tClear').onclick=()=>{for(const t of[...tribes])kill(t);renderTribes();};
 renderChron();}
const css=document.createElement('style');css.textContent=`
#tList{display:flex;flex-direction:column;gap:8px;margin-top:6px}
.tc{border:1px solid var(--line);border-radius:10px;padding:9px 10px;font-size:13px;cursor:pointer}
.tc.open{border-color:rgba(65,216,200,.5)}
.tc h4{margin:0;font-size:14px;display:flex;align-items:center;gap:6px}
.tc h4 i{width:10px;height:10px;border-radius:50%}
.tc .m{color:var(--mute)}
.tc .res{display:grid;grid-template-columns:repeat(5,1fr);gap:2px;margin:6px 0 2px;text-align:center}
.tc .res b{display:block;font-size:13px;color:var(--ink)}
.tc .acts{display:flex;gap:6px;margin-top:6px}
#chron{list-style:none;margin:0;padding:0;font-size:13px;color:var(--mute);max-height:300px;overflow:auto}
#chron li{display:flex;gap:7px;padding:5px 0;border-bottom:1px solid var(--line)}
#chron li i{flex:none;width:8px;height:8px;border-radius:50%;margin-top:5px}
#chron b{color:var(--ink);font-weight:600}
#tForm{border:1px solid rgba(65,216,200,.4);border-radius:10px;padding:10px;margin-top:8px}
#tForm input[type=text]{width:100%;background:#2a211a;border:1px solid var(--line);border-radius:9px;padding:8px;color:var(--ink);font:inherit;font-size:16px;min-height:38px}
#tForm .cols{display:flex;gap:6px;margin:6px 0}
#tForm .cols button{width:30px;height:30px;border-radius:50%;border:2px solid transparent}
#tForm .cols button[aria-pressed=true]{border-color:#fff}
`;document.head.appendChild(css);
let openId=null;
function openTribe(id){openId=id;renderTribes();}
function renderTribes(){const el=$('#tList');if(!el)return;
 el.innerHTML=tribes.map(t=>{const at=Object.entries(t.war).filter(([,v])=>v).map(([id])=>tribes.find(x=>x.id==id)).filter(Boolean).map(x=>x.name);
  const nb=t.home?t.home.b.length:0,r=t.res;
  return`<div class="tc${openId===t.id?' open':''}" data-id="${t.id}"><h4><i style="background:${t.color}"></i>${esc(t.name)}</h4>
  <div class="m">${esc(ERAS[t.era]?ERAS[t.era].label:'Custom')} · ${TECH[t.tech]} · ${Math.round(t.pop)} people · ${nb} buildings</div>
  <div class="m">${esc(t.status)}${at.length?` <b style="color:#e0583f">against ${esc(at.join(', '))}</b>`:''}</div>
  ${openId===t.id?`<div class="res">${[['Food',r.food],['Wood',r.wood],['Stone',r.stone],['Ore',r.ore],['Metal',r.metal]].map(([k,v])=>`<span>${k}<b>${Math.round(v)}</b></span>`).join('')}</div>
  <div class="m">Next goal: ${t.want?esc(NAMES[t.want]):'none'} · Knowledge ${Math.round(t.know)}${t.tech<TECH.length-1?' / '+TECH_K[t.tech+1]:''}</div>
  <div class="acts"><button class="btn" data-a="edit">Edit personality</button><button class="btn" data-a="go">Go to</button><button class="btn" data-a="del">Remove</button></div>`:''}</div>`;}).join('')||'<p class="sub">No tribes yet.</p>';
 el.onclick=e=>{const c=e.target.closest('.tc');if(!c)return;const t=tribes.find(x=>x.id==c.dataset.id);const a=e.target.dataset.a;
  if(a==='edit')openForm(t);else if(a==='del'){log(t,`${t.name} were removed from the world.`);kill(t);}else if(a==='go'){const p=t.home||t.band;if(p){ES.cam.tx=WX(p.x);ES.cam.tz=WX(p.z);ES.cam.zoom=Math.min(ES.cam.zoom,70);}}
  else{openId=openId===t.id?null:t.id;renderTribes();}};}
function openForm(t){
 const f=$('#tForm');f.hidden=false;editing=t;
 const era=t?t.era:'archaic',tr=t?t.traits:ERAS[era].traits,col=t?t.color:COLORS[tribes.length%COLORS.length];
 f.innerHTML=`<label class="sl" style="display:block"><span>Name</span><input type="text" id="fName" value="${esc(t?t.name:pickR(ERAS[era].names))}" maxlength="30"></label>
 ${t?'':`<div class="row"><select id="fEra">${Object.entries(ERAS).map(([k,e])=>`<option value="${k}">${e.label}</option>`).join('')}</select></div>`}
 <div class="cols">${COLORS.map(c=>`<button type="button" data-c="${c}" style="background:${c}" aria-label="Colour ${c}" aria-pressed="${c===col}"></button>`).join('')}</div>
 <div id="fTr">${TRAITS.map(([k,n,lo,hi])=>`<label class="sl"><span>${n}</span><span id="fv_${k}">${lo&&hi?'':''}</span><input type="range" min="0" max="1" step=".05" id="f_${k}" value="${tr[k]}"></label>`).join('')}</div>
 ${t?'':`<div class="row"><select id="fArr"><option value="edge">Walk in from the edge of the map</option><option value="click">I will click where they start</option></select></div>`}
 <div class="row"><button class="btn pri" type="submit" style="flex:1">${t?'Save':'Add tribe'}</button><button class="btn" type="button" id="fCancel">Cancel</button></div>`;
 const showV=()=>TRAITS.forEach(([k,,lo,hi])=>{const v=+$('#f_'+k).value;$('#fv_'+k).textContent=lo?(v<.35?lo:v>.65?hi:'Balanced'):Math.round(v*100)+'%';});
 showV();$('#fTr').oninput=showV;
 if(!t)$('#fEra').onchange=e=>{const er=ERAS[e.target.value];TRAITS.forEach(([k])=>$('#f_'+k).value=er.traits[k]);$('#fName').value=pickR(er.names);showV();};
 f.querySelector('.cols').onclick=e=>{const b=e.target.closest('button');if(!b)return;f.querySelectorAll('.cols button').forEach(x=>x.setAttribute('aria-pressed',x===b));};
 $('#fCancel').onclick=()=>{f.hidden=true;placing=null;ES.clickHook=null;};
 f.onsubmit=e=>{e.preventDefault();const traits={};TRAITS.forEach(([k])=>traits[k]=+$('#f_'+k).value);const color=f.querySelector('.cols button[aria-pressed=true]').dataset.c,name=$('#fName').value.trim()||'Nameless';
  if(t){t.traits=traits;t.color=color;t.rgb=hex(color);t.name=name;log(t,`${name} changed their ways.`);f.hidden=true;renderTribes();return;}
  const o={era:$('#fEra').value,traits,color,name};
  if($('#fArr').value==='click'){placing=o;ES.flash('Click the map where the tribe should start.');ES.clickHook=p=>{ES.clickHook=null;placing=null;addTribe(o,[p[0],p[1]]);};}
  else addTribe(o);f.hidden=true;};}

/* ---------------- lifecycle ---------------- */
let oreMarks=[],pending=[];
function reset(){
 N=ES.N;G=N>>2;eco=ES.eco;tribes=[];herds=[];schools=[];chron=[];day=0;dayT=0;lastEco=ES.ecoVer;
 for(const el of labels.values())el.remove();labels.clear();
 const nz=ES.mkNoise(ES.seed+909);ore=new Float32Array(N*N);oreMarks=[];
 for(let z=0;z<N;z++)for(let x=0;x<N;x++){const k=(z*N+x)*4,h=eco[k],v=nz.fbm(x/N*7,z/N*7,3);ore[z*N+x]=sm(.2,.45,v)*sm(12,18,h)*(eco[k+1]<.05?1:0);}
 for(let k=0;k<4000&&oreMarks.length<26;k++){const x=4+Math.floor(rnd()*(N-8)),z=4+Math.floor(rnd()*(N-8));if(ore[z*N+x]>.6&&!oreMarks.some(o=>dist(o[0],o[1],x,z)<10))oreMarks.push([x,z,rnd()*6]);}
 buildCoarse();animalMaps();
 for(let i=0;i<7;i++){const p=randCell((x,z)=>D(x,z)<.02&&B(x,z)>.4);if(p)spawnHerd(...p);}
 for(let i=0;i<10;i++){const p=randCell((x,z)=>D(x,z)>1);if(p)spawnSchool(...p);}
 animalMaps();
 log(null,'The land lies empty. Animals graze the meadows and fish move through the water.');
 pending=[[3,{era:'archaic'}],[7,{era:'medieval'}]];
 renderTribes();
}
ES.hooks.generate.push(reset);ES.hooks.frame.push(frame);ES.hooks.render.push(render);ES.hooks.after.push(after);
panel();
window.__world={bestSite,siteScore,get C(){return C},get tribes(){return tribes},get herds(){return herds},get schools(){return schools},dailyTick,addTribe,get chron(){return chron}};
})();
