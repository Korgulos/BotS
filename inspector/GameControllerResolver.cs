using System.Reflection;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
namespace SwgohInspector;
// Read existing bindings/fields only. Do not invoke Injector.Get or construct a controller.
internal static class GameControllerResolver
{
 internal static TerritoryDomainController? InspectTerritory()
 {
  var binder=Injector._instance?.TryCast<Injector>()?._binder?.TryCast<Binder>();
  if(binder?._typeMap==null)return null;
  if(binder._typeMap.TryGetValue(Il2CppType.Of<TerritoryDomainController>(),out var direct))
   return direct?.TryCast<Binding>()?._instance?.TryCast<TerritoryDomainController>();
  if(binder._typeMap.TryGetValue(Il2CppType.Of<GuildDomainController>(),out var guild))
   return guild?.TryCast<Binding>()?._instance?.TryCast<GuildDomainController>()?._territoryDC;
  return null;
 }
 internal static StatModDomainController? InspectMods()
 {
  var binder=Injector._instance?.TryCast<Injector>()?._binder?.TryCast<Binder>();
  if(binder?._typeMap==null||!binder._typeMap.TryGetValue(Il2CppType.Of<StatModDomainController>(),out var raw))return null;
  return raw?.TryCast<Binding>()?._instance?.TryCast<StatModDomainController>();
 }
 internal sealed class Result
 {
  internal EnergyRewardsController? Energy;internal ShipmentDomainController? Shipments;internal InventoryDomainController? Inventory;internal InboxMessageDomainController? Inbox;
  internal string ShipmentSource="",InventorySource="",InboxSource="",Problem="";internal int Bindings,Objects;
  internal int ShipmentCandidates,InventoryCandidates;
  internal object View()=>new {shipmentController=Shipments!=null,inventoryController=Inventory!=null,shipmentSource=ShipmentSource,inventorySource=InventorySource,
   bindingsRead=Bindings,objectsRead=Objects,shipmentCandidates=ShipmentCandidates,inventoryCandidates=InventoryCandidates,problem=Problem,
   mode="existing instances only",purchaseSent=false};
 }
 private static readonly HashSet<Type> Follow=new(){typeof(ShipmentDomainController),typeof(InventoryDomainController),typeof(StoreShipmentController),typeof(PopupShipmentsController),typeof(InjectorProxy),typeof(InboxMessageDomainController),typeof(InboxController),typeof(EnergyRewardsController),typeof(ObjectivesDailyQuestSubController),typeof(PlayerService)};
 internal static Result Inspect(bool requireInbox=false,bool requireEnergy=false)
 {
  var result=new Result();
  try
  {
   var injector=Injector._instance?.TryCast<Injector>();
   var binder=injector?._binder?.TryCast<Binder>();
   if(binder==null){result.Problem="Registar postojećih instanci još nije dostupan. Sačekaj da se igra učita.";return result;}
   var queue=new Queue<(Il2CppSystem.Object Node,string Source,int Depth)>();
   void Enqueue(Il2CppSystem.Object node,string source,int depth){if(queue.Count<8192)queue.Enqueue((node,source,depth));}
   var seenBindings=new HashSet<IntPtr>();
   void BindingRoot(IBinding? raw,string source)
   {
    if(raw==null||result.Bindings>=2048||!seenBindings.Add(raw.Pointer))return;result.Bindings++;
    var instance=raw.TryCast<Binding>()?._instance;
    if(instance!=null)Enqueue(instance,source,0);
   }
   // Prefer a live instance bound directly to the requested native type.
   if(binder._typeMap!=null)
   {
    if(requireEnergy&&binder._typeMap.TryGetValue(Il2CppType.Of<EnergyRewardsController>(),out var directEnergy))BindingRoot(directEnergy,"typed energy binding");
    if(requireInbox&&binder._typeMap.TryGetValue(Il2CppType.Of<InboxMessageDomainController>(),out var directInbox))BindingRoot(directInbox,"typed inbox binding");
    if(binder._typeMap.TryGetValue(Il2CppType.Of<ShipmentDomainController>(),out var directShipment))BindingRoot(directShipment,"typed shipment binding");
    if(binder._typeMap.TryGetValue(Il2CppType.Of<InventoryDomainController>(),out var directInventory))BindingRoot(directInventory,"typed inventory binding");
    foreach(var binding in binder._typeMap.Values){BindingRoot(binding,"type binding");if(result.Bindings>=2048)break;}
   }
   if(binder._nameMap!=null)foreach(var binding in binder._nameMap.Values){BindingRoot(binding,"named binding");if(result.Bindings>=2048)break;}
   var energyControllers=new ExistingInstanceSet<EnergyRewardsController>();
   var seen=new HashSet<IntPtr>();var shipments=new ExistingInstanceSet<ShipmentDomainController>();var inventories=new ExistingInstanceSet<InventoryDomainController>();var inboxes=new ExistingInstanceSet<InboxMessageDomainController>();
   while(queue.Count>0&&result.Objects<4096)
   {
    var (node,source,depth)=queue.Dequeue();if(!seen.Add(node.Pointer))continue;result.Objects++;
    if(requireEnergy){var energy=node.TryCast<EnergyRewardsController>();if(energy!=null)energyControllers.Add(node.Pointer,energy,source,source=="typed energy binding");if(energyControllers.Source=="typed energy binding"){result.Energy=energyControllers.Selected;return result;}}
    if(requireInbox){var inbox=node.TryCast<InboxMessageDomainController>();if(inbox!=null)inboxes.Add(node.Pointer,inbox,source,source=="typed inbox binding");if(inboxes.Source=="typed inbox binding"){result.Inbox=inboxes.Selected;result.InboxSource=inboxes.Source;return result;}}
    var shipment=node.TryCast<ShipmentDomainController>();
    if(shipment!=null){shipments.Add(node.Pointer,shipment,source,source=="typed shipment binding");}
    var inventory=node.TryCast<InventoryDomainController>();
    if(inventory!=null){inventories.Add(node.Pointer,inventory,source,source=="typed inventory binding");}
    if(!requireInbox&&!requireEnergy&&shipments.Source=="typed shipment binding"&&inventories.Source=="typed inventory binding")
    {
     result.Shipments=shipments.Selected;result.Inventory=inventories.Selected;
     result.ShipmentSource=shipments.Source;result.InventorySource=inventories.Source;
     result.ShipmentCandidates=shipments.Count;result.InventoryCandidates=inventories.Count;return result;
    }
    if(depth>=2)continue;
    // Cached injected references are already-created objects, not factory calls.
    var proxy=node.TryCast<InjectorProxy>();var cached=proxy?._cachedObjects;
    if(cached!=null)for(int i=0;i<Math.Min(cached.Length,64);i++){var value=cached[i];if(value!=null)Enqueue(value,"injector proxy cache",depth+1);}
    try
    {
    var typeName=node.GetIl2CppType().FullName;
    var managed=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType(typeName,false)).FirstOrDefault(t=>t!=null);
    if(managed==null)continue;
    var wrapped=node.TryCastTo(managed);if(wrapped==null)continue;
    for(Type? owner=managed;owner!=null&&owner!=typeof(Il2CppSystem.Object);owner=owner.BaseType)
    foreach(var property in owner.GetProperties(BindingFlags.Instance|BindingFlags.Public|BindingFlags.DeclaredOnly))
    {
     if(!Follow.Contains(property.PropertyType)||property.GetMethod==null||property.GetIndexParameters().Length!=0)continue;
     if(owner.GetField("NativeFieldInfoPtr_"+property.Name,BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)==null)continue;
     try{if(property.GetValue(wrapped) is Il2CppSystem.Object child)Enqueue(child,owner.Name+"."+property.Name,depth+1);}catch{/* Leave unavailable references unread. */}
    }
    }catch{/* An unrelated registered object may have unavailable wrapper metadata. */}
   }
   result.ShipmentCandidates=shipments.Count;result.InventoryCandidates=inventories.Count;
   result.Energy=energyControllers.Selected;
   if(requireEnergy&&result.Energy==null)result.Problem=energyControllers.Count>1?"Više energy kontrolera; Claim je blokiran.":"Otvori Quests u igri pa ponovi proveru energy nagrada.";
   result.Inbox=inboxes.Selected;result.InboxSource=inboxes.Source;
   result.Shipments=shipments.Selected;result.ShipmentSource=shipments.Source;
   result.Inventory=inventories.Selected;result.InventorySource=inventories.Source;
   if(requireInbox&&result.Inbox==null)result.Problem=inboxes.Count>1?"Više inbox kontrolera; Claim je blokiran.":"Otvori inbox u igri, pa ponovi proveru poruke.";
   if(!requireInbox&&!requireEnergy&&(result.Shipments==null||result.Inventory==null))result.Problem=shipments.Count>1||inventories.Count>1?"Pronađeno je više instanci; kupovina je blokirana jer kontekst nije jednoznačan.":"Kontroleri još nisu dostupni kao postojeće instance. Otvori shipments u igri pa ponovi proveru.";
  }
  catch(Exception ex){result.Problem="Čitanje registra nije uspelo ("+ex.GetType().Name+"). Akcija nije poslata.";}
  return result;
 }
}
