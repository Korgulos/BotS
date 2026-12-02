/* Each purchase requires a live quote and one-use confirmation; no bulk authorization. */
const ShopPolicy = (() => {
  const currencies = new Set(['GRIND','PVP_CURRENCY','WAR_SHIP_CURRENCY','FORCE_POINT','PVP_SHIP_CURRENCY','SHARD_CURRENCY','GUILD_CURRENCY','RAID_REWARD_CURRENCY_01','RAID_REWARD_CURRENCY_02','RAID_REWARD_CURRENCY_03','EPISODE_CURRENCY','SHIP_GRIND','TERRITORY_BATTLE_CURRENCY','TERRITORY_BATTLE_CURRENCY_02','TERRITORY_BATTLE_CURRENCY_03','SOCIAL','SEASONS_CURRENCY','CONQUEST_CURRENCY','GL_EVENT_CURRENCY','ERA_CURRENCY']);
  function reason(item) {
    if(['PREMIUM','REALMONEY'].includes(item.cost?.definition))return 'Zabranjena valuta';
    if(item.purchased)return 'Već kupljeno';
    if(item.requirement)return 'Uslov zahteva proveru u igri';
    if(!item.itemId||item.itemId==='[unavailable]'||!item.reward?.definition||item.reward.definition==='[unavailable]')return 'Nepotpuna ponuda';
    if(item.cost?.type!=='CURRENCY'||!currencies.has(item.cost.definition))return 'Nepoznata valuta';
    if(!Number.isSafeInteger(item.cost.minQuantity)||item.cost.minQuantity<0||item.cost.minQuantity!==item.cost.maxQuantity)return 'Nepotvrđena cena';
    if(!Number.isSafeInteger(item.reward.minQuantity)||item.reward.minQuantity<=0||item.reward.minQuantity!==item.reward.maxQuantity)return 'Nepotvrđena količina';
    return '';
  }
  function timingReason(item, now=Date.now()) {
    const seconds=now/1000;
    for(const [raw,label] of [[item.nextRefresh,'Prodavnica je dostigla vreme osvežavanja'],[item.ends,'Ponuda je istekla']]) {
      if(raw==null||raw===''||raw==='0')continue;
      const timestamp=Number(raw);
      if(!Number.isSafeInteger(timestamp)||timestamp<=0)return 'Vreme ponude zahteva proveru';
      if(timestamp<=seconds)return label;
    }
    const start=Number(item.starts||0);
    if(!Number.isSafeInteger(start)||start<0)return 'Vreme ponude zahteva proveru';
    if(start>seconds)return 'Ponuda još nije počela';
    return '';
  }
  const clockFormatter=new Intl.DateTimeFormat('en-GB',{timeZone:'Europe/Belgrade',year:'numeric',month:'2-digit',day:'2-digit',hour:'2-digit',minute:'2-digit',second:'2-digit',hourCycle:'h23'});
  function belgradeClock(now){
    const p=Object.fromEntries(clockFormatter.formatToParts(new Date(now)).map(x=>[x.type,x.value]));
    const offset=(Date.UTC(+p.year,+p.month-1,+p.day,+p.hour,+p.minute,+p.second)-Math.floor(now/1000)*1000)/60000;
    return {hour:+p.hour,minute:+p.minute,summer:offset===120};
  }
  function nextRefresh(now=Date.now()){
    let candidate=Math.floor(now/60000)*60000+60000;
    for(let i=0;i<1800;i++,candidate+=60000){const p=belgradeClock(candidate);if(p.minute===0&&(p.summer?[2,8,14,20]:[1,7,13,19]).includes(p.hour))return {at:candidate,label:String(p.hour).padStart(2,'0')+':00',summer:p.summer};}
    throw Error('Nije moguće odrediti sledeći termin osvežavanja.');
  }
  function sameOffer(a,b){return a.shop===b.shop&&a.itemId===b.itemId&&String(a.nextRefresh||'')===String(b.nextRefresh||'')&&a.reward?.definition===b.reward?.definition&&a.reward?.minQuantity===b.reward?.minQuantity&&a.reward?.maxQuantity===b.reward?.maxQuantity&&a.cost?.definition===b.cost?.definition&&a.cost?.type===b.cost?.type&&a.cost?.minQuantity===b.cost?.minQuantity&&a.cost?.maxQuantity===b.cost?.maxQuantity;}
  function reconcilePlan(plan,items){const current=new Map(items.map(x=>[key(x),x]));const kept=new Map();for(const [id,old] of plan){const item=current.get(id);if(item&&!reason(item)&&!item.duplicate&&sameOffer(old,item))kept.set(id,item)}return kept;}
  const key=x=>x.shop+'|'+x.itemId;
  function totals(items){let map=new Map();for(let x of items){let k=x.cost.definition,n=(map.get(k)||0)+x.cost.minQuantity;if(!Number.isSafeInteger(n))throw Error('Zbir cene je prevelik.');map.set(k,n)}return [...map].sort((a,b)=>a[0].localeCompare(b[0]));}
  return {reason,timingReason,key,totals,belgradeClock,nextRefresh,reconcilePlan,sameOffer};
})();
if(typeof module!=='undefined')module.exports=ShopPolicy;
else {
let shopData=null,shopBusy=false,shopItems=[],shopPlan=new Map(),shopNotice='',shopConnected=false,shopWindow='',purchaseBusy=false,purchaseToken=null;
const shopLabel=c=>c==='GRIND'?'Credits':c==='PREMIUM'?'Crystals':c==='REALMONEY'?'Pravi novac':c;
function shopUsable(){return shopConnected&&shopData?.available;}
function shopStatus(){
 let n=$('#shopStatus');
 if(!shopData?.available){n.textContent='Još nema ponuda. Uključi HTTP praćenje pre nego što igra učita GetInitialData ili RefreshShipments; zatim otvori ovaj panel.';return}
 n.textContent='Poslednji odgovor igre: '+new Date(shopData.observedAt).toLocaleString()+' · '+shopData.offers.shipmentCount+' prodavnica. '+(!shopConnected?'Veza sa igrom nije potvrđena. ':'')+(shopData.offers.truncated?'Ukupan prikaz je skraćen. ':'')+shopNotice;
}
async function shipmentRefresh(){
 if(shopBusy)return;shopBusy=true;$('#shopReload').disabled=true;
 try{
  const data=await api('/api/shipments');shopConnected=true;
  const changed=!shopData||shopData.revision!==data.revision;
  shopData=data;
  if(changed){
   shopItems=[];
   if(data.available)for(let board of data.offers.shipments)for(let item of board.items)shopItems.push({...item,shop:board.type,nextRefresh:board.nextRefresh,truncated:board.truncated});
   const counts=new Map();for(let x of shopItems)counts.set(ShopPolicy.key(x),(counts.get(ShopPolicy.key(x))||0)+1);
   for(let x of shopItems)x.duplicate=counts.get(ShopPolicy.key(x))>1;
   const previousCount=shopPlan.size;shopPlan=ShopPolicy.reconcilePlan(shopPlan,shopItems);
   shopNotice=shopPlan.size<previousCount?'Kupljene ili promenjene stavke uklonjene su iz plana.':'';
   if(shopPlan.size<previousCount)$('#shopReviewPanel').hidden=true;
   for(let [id,values,label] of [['#shopType',shopItems.map(x=>x.shop),'Sve prodavnice'],['#shopCurrency',shopItems.map(x=>x.cost?.definition||'NEPOZNATO'),'Sve valute']]){
    let select=$(id),old=select.value;select.replaceChildren(el('option',label));select.firstChild.value='';
    for(let value of [...new Set(values)].sort()){let o=el('option',id==='#shopCurrency'?shopLabel(value):value);o.value=value;select.append(o)}select.value=[...select.options].some(x=>x.value===old)?old:'';
   }
  }
  const windowState=String(shopUsable())+'|'+shopItems.map(x=>ShopPolicy.timingReason(x)).join('|');shopStatus();if(changed||windowState!==shopWindow){renderShop();renderShopPlan()}shopWindow=windowState;
 }catch(e){shopConnected=false;shopStatus();renderShop();renderShopPlan();error(e)}finally{shopBusy=false;$('#shopReload').disabled=false}
}
function shopReason(x){return ShopPolicy.reason(x)||(x.duplicate?'Dupliran ID ponude':!shopConnected?'Veza sa igrom nije potvrđena':!shopData?.available?'Nema liste ponuda':ShopPolicy.timingReason(x));}
function renderShop(){
 let q=$('#shopSearch').value.trim().toLowerCase(),type=$('#shopType').value,currency=$('#shopCurrency').value;
 let filtered=shopItems.filter(x=>(!type||x.shop===type)&&(!currency||(x.cost?.definition||'NEPOZNATO')===currency)&&(!$('#shopHidePurchased').checked||!x.purchased)&&(!$('#shopHidePremium').checked||!['PREMIUM','REALMONEY'].includes(x.cost?.definition))&&(!q||[x.itemId,x.reward?.definition].some(v=>v?.toLowerCase().includes(q))));
 $('#shopCount').textContent=`Prikazano ${filtered.length} od ${shopItems.length} učitanih ponuda.`+(shopItems.some(x=>x.truncated)?' Neke prodavnice imaju skraćenu listu.':'');
 let body=$('#shopRows');body.replaceChildren();
 for(let x of filtered){
  let row=el('tr'),name=el('td',x.reward?.definition||'Nepoznat predmet');name.append(el('small','ID '+x.itemId,'shop-code'));
  let cost=el('td',x.cost?x.cost.minQuantity+' '+shopLabel(x.cost.definition):'Nepoznata cena');
  let reason=shopReason(x),status=el('td',reason||'Za pregled',reason?'shop-blocked':'shop-ready');
  let actions=el('td'),button=el('button',shopPlan.has(ShopPolicy.key(x))?'U planu':'Dodaj');button.disabled=!!reason||shopPlan.has(ShopPolicy.key(x));button.setAttribute('aria-label','Dodaj ponudu '+x.itemId);
  button.onclick=()=>{if(shopReason(x))return;shopPlan.set(ShopPolicy.key(x),x);$('#shopReviewPanel').hidden=true;renderShop();renderShopPlan()};actions.append(button);
  let shopCell=el('td',x.shop);shopCell.append(el('small','Refresh (server): '+x.nextRefresh,'shop-code'));row.append(name,shopCell,el('td',x.reward?x.reward.minQuantity+'–'+x.reward.maxQuantity:'—'),cost,status,actions);body.append(row);
 }
 if(!filtered.length){let row=el('tr'),cell=el('td',shopData?.available?'Nema ponuda za ove filtere.':'Čekamo odgovor igre.','hint');cell.colSpan=6;row.append(cell);body.append(row)}
}
function renderShopPlan(){
 let p=$('#shopPlan');p.replaceChildren();
 if(!shopPlan.size)p.append(el('p','Dodaj ponude za pregled. Crystals i nepoznate cene ne mogu u plan.','hint'));
 for(let [k,x] of shopPlan){let box=el('div',undefined,'plan-item');box.append(el('strong',x.reward.definition),el('p',x.reward.minQuantity+' kom. · '+x.cost.minQuantity+' '+shopLabel(x.cost.definition)),el('small',x.shop+' · ID '+x.itemId,'shop-code'));let b=el('button','Ukloni');b.setAttribute('aria-label','Ukloni ponudu '+x.itemId);b.onclick=()=>{shopPlan.delete(k);$('#shopReviewPanel').hidden=true;renderShop();renderShopPlan()};box.append(b);let buy=el('button','Proveri za kupovinu');buy.disabled=purchaseBusy;buy.setAttribute('aria-label','Proveri kupovinu '+x.itemId);buy.onclick=()=>preparePurchase(x);box.append(buy);p.append(box)}
 if(shopPlan.size){p.append(el('h3','Ukupna planirana potrošnja'),kvTable(ShopPolicy.totals([...shopPlan.values()]).map(([c,n])=>[shopLabel(c),n])));p.append(el('p','Saldo i trenutna cena proveravaju se pre potvrde svake pojedinačne kupovine.','hint'))}
 $('#shopReview').disabled=!shopPlan.size||[...shopPlan.values()].some(shopReason);$('#shopClear').disabled=!shopPlan.size;
 if(!shopUsable()||[...shopPlan.values()].some(shopReason))$('#shopReviewPanel').hidden=true;
}
$('#shipmentsTab').onclick=()=>{changeView('shipments');shipmentRefresh()};
$('#shopReload').onclick=shipmentRefresh;
for(let id of ['#shopSearch','#shopType','#shopCurrency','#shopHidePurchased','#shopHidePremium'])$(id).addEventListener(id==='#shopSearch'?'input':'change',renderShop);
$('#shopClear').onclick=()=>{shopPlan.clear();$('#shopReviewPanel').hidden=true;renderShop();renderShopPlan()};
$('#shopReview').onclick=()=>{
 if(!shopPlan.size||[...shopPlan.values()].some(shopReason))return;
 let p=$('#shopReviewPanel');p.replaceChildren(el('h3','Pregled plana · nije poslato'));
 let list=el('ol');for(let x of shopPlan.values())list.append(el('li',`${x.reward.definition} × ${x.reward.minQuantity} za ${x.cost.minQuantity} ${shopLabel(x.cost.definition)} (${x.shop}, ID ${x.itemId})`));p.append(list,el('p','Plan nije zajedničko odobrenje. Svaku stavku proveravaš i potvrđuješ posebno.','hint'));
 p.append(el('p','Za pojedinačnu kupovinu koristi „Proveri za kupovinu” uz izabranu stavku.','hint'));p.hidden=false;
};
$('#shopControllers').onclick=async()=>{
 const button=$('#shopControllers');button.disabled=true;const panel=purchasePanel();panel.replaceChildren(el('h3','Provera postojećih kontrolera…'));
 try{const d=await api('/api/purchase/controllers');panel.replaceChildren(el('h3','Kontroleri igre'),kvTable([['Shipments',d.shipmentController?'Pronađen':'Nije pronađen'],['Inventory',d.inventoryController?'Pronađen':'Nije pronađen'],['Izvor shipments',d.shipmentSource||'—'],['Izvor inventory',d.inventorySource||'—'],['Pročitane registracije',d.bindingsRead],['Pročitane instance',d.objectsRead]]));if(d.problem)panel.append(el('p',d.problem,'shop-blocked'));panel.append(el('p','Provera samo čita postojeće instance. Kupovina nije poslata.','hint'));}
 catch(e){panel.replaceChildren(el('h3','Kontroleri nisu provereni'),el('p',e.message,'shop-blocked'));}finally{button.disabled=false}
};
async function purchasePost(path,payload){
 const control=new AbortController(),timeout=setTimeout(()=>control.abort(),6500);
 try{const r=await fetch(path,{method:'POST',headers:{'Content-Type':'application/json','X-Inspector-Key':key},body:JSON.stringify(payload),signal:control.signal});const d=await r.json();if(!r.ok||d.error)throw Error(d.error||'HTTP '+r.status);return d}finally{clearTimeout(timeout)}
}
function purchasePanel(){let p=$('#purchasePanel');p.hidden=false;return p;}
async function preparePurchase(x){
 if(purchaseBusy)return;purchaseBusy=true;purchaseToken=null;renderShopPlan();
 const panel=purchasePanel();panel.replaceChildren(el('h3','Provera u igri…'));
 try{
  const d=await purchasePost('/api/purchase/prepare',{shop:x.shop,itemId:x.itemId,reward:x.reward.definition,quantity:x.reward.minQuantity,currency:x.cost.definition,price:x.cost.minQuantity});
  purchaseToken=d.token;let q=d.quote;
  panel.replaceChildren(el('h3','Potvrdi jednu kupovinu'),kvTable([['Predmet',q.reward],['Količina',q.quantity],['Cena',q.price+' '+shopLabel(q.currency)],['Saldo',q.balance],['Posle kupovine',q.balanceAfter],['Prodavnica',q.shop],['ID ponude',q.itemId]]),el('p','Provera važi 30 sekundi. Neposredno pre slanja ponovo proveravamo cenu i saldo.','hint'));
  let label=el('label'),check=el('input');check.type='checkbox';label.append(check,document.createTextNode('Odobravam ovu jednu kupovinu za '+q.price+' '+shopLabel(q.currency)+'.'));
  let commit=el('button','Potvrdi kupovinu');commit.disabled=true;check.onchange=()=>{commit.disabled=!check.checked||Date.now()>Date.parse(d.expiresAt)};
  let cancel=el('button','Odustani');cancel.onclick=()=>{purchaseToken=null;panel.hidden=true;purchaseBusy=false;renderShopPlan()};
  commit.onclick=async()=>{
   if(!check.checked||purchaseToken!==d.token)return;
   commit.disabled=true;check.disabled=true;cancel.disabled=true;
   panel.append(el('p','Zahtev se šalje. Nemoj ponavljati kupovinu dok se ne utvrdi rezultat.','hint'));
   try{const result=await purchasePost('/api/purchase/commit',{token:d.token,confirmed:true});showPurchaseResult(result,x)}
   catch(e){panel.append(el('p','Veza nije potvrdila odgovor: '+e.message+'. Proveravam status bez ponovnog slanja.','shop-blocked'));}
   pollPurchase(d.token,x);
  };
  panel.append(label,commit,cancel);
 }catch(e){panel.replaceChildren(el('h3','Kupovina nije pripremljena'),el('p',e.message,'shop-blocked'));purchaseBusy=false;renderShopPlan()}
}
function showPurchaseResult(d,x){
 const panel=purchasePanel(),states={sending:'Kupovina poslata · čekamo odgovor',succeeded:'Kupovina uspešna',failed:'Kupovina odbijena',uncertain:'Ishod nije potvrđen · ne ponavljaj kupovinu',notSent:'Nema zabeleženog slanja'};
 panel.replaceChildren(el('h3',states[d.state]||'Nepoznat status'),el('p','Rezultat: '+(d.code||'čeka se'),'hint'));
 if(d.state==='succeeded'){for(let item of shopItems)if(ShopPolicy.key(item)===ShopPolicy.key(x)&&String(item.nextRefresh)===String(x.nextRefresh))item.purchased=true;const planned=shopPlan.get(ShopPolicy.key(x));if(planned&&String(planned.nextRefresh)===String(x.nextRefresh))shopPlan.delete(ShopPolicy.key(x));purchaseBusy=false;purchaseToken=null;renderShop();renderShopPlan()}
 if(d.state==='failed'){purchaseBusy=false;purchaseToken=null;renderShopPlan()}
 if(d.state==='uncertain'||d.state==='notSent')panel.append(el('p','Proveri predmet i stanje valute u igri. Automatsko ponavljanje je isključeno.','shop-blocked'));
}
async function pollPurchase(token,x){
 try{const d=await api('/api/purchase/status?token='+encodeURIComponent(token));showPurchaseResult(d,x);if(d.state==='sending')setTimeout(()=>pollPurchase(token,x),1200)}
 catch(e){purchasePanel().append(el('p','Status nije dostupan. Proveri kupovinu u igri; zahtev neće biti ponovljen.','shop-blocked'))}
}
let nextShopRefresh=null;
function updateRefreshClock(){
 const now=Date.now();if(!nextShopRefresh||nextShopRefresh.at<=now)nextShopRefresh=ShopPolicy.nextRefresh(now);
 const seconds=Math.max(0,Math.ceil((nextShopRefresh.at-now)/1000));
 const remaining=[Math.floor(seconds/3600),Math.floor(seconds%3600/60),seconds%60].map(x=>String(x).padStart(2,'0')).join(':');
 $('#shopRefreshClock').textContent='Sledeće dnevno osvežavanje: '+nextShopRefresh.label+' · za '+remaining+' · Beograd, '+(nextShopRefresh.summer?'letnja':'zimska')+' satnica';
}
updateRefreshClock();setInterval(()=>{if(view==='shipments'&&!document.hidden)updateRefreshClock()},1000);
setInterval(()=>{if(view==='shipments'&&!document.hidden)shipmentRefresh()},3000);
}
