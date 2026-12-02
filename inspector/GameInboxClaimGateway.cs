using Il2CppInterop.Runtime;
namespace SwgohInspector;
internal sealed class GameInboxClaimGateway:IInboxClaimGateway
{
 private readonly InboxSnapshot snapshot;private readonly List<object> roots=new();private InboxMessageDomainController? validated;
 internal GameInboxClaimGateway(InboxSnapshot snapshot){this.snapshot=snapshot;}
 public InboxClaimQuote Read(string reference)
 {
  validated=null;string id=snapshot.Resolve(reference);var resolved=GameControllerResolver.Inspect(true);
  var controller=resolved.Inbox??throw new InvalidOperationException(resolved.Problem);
  var list=controller._InboxMessages_k__BackingField;InboxMessageDO? found=null;
  for(int i=0;i<Math.Min(list?.Count??0,1000);i++)if(list![i]?.Id==id){if(found!=null)throw new InvalidOperationException("Poruka nije jednoznačna.");found=list[i];}
  if(found==null)throw new InvalidOperationException("Poruka više nije dostupna u igri. Možda je već preuzeta.");
  // DeletableOnActionLink alone is not an action link. The captured protobuf
  // ActionLink is checked by ValidateClaimPreview; actual custom actions remain blocked.
  var quote=new InboxClaimQuote {InternalId=id,Reference=reference,Type=InboxClaimCoordinator.NormalizeMessageType(found.MessageType.ToString()),SubjectKey=found.SubjectKey,Starts=found.StartTime,Expires=found.ExpireTime,
   Special=found.ClaimableEntitlement!=null||found.CustomButtonActionLink!=null||!string.IsNullOrEmpty(found.CustomButtonLocKey)};
  var reasons=new List<string>();
  if(found.ClaimableEntitlement!=null)reasons.Add("ClaimableEntitlement");
  if(found.CustomButtonActionLink!=null)reasons.Add("CustomButtonActionLink");
  if(!string.IsNullOrEmpty(found.CustomButtonLocKey))reasons.Add("CustomButtonLocKey");
  quote.SpecialReason=string.Join(", ",reasons);
  var items=found.Attachment;int count=items?.Count??0;
  if(count<1||count>32)throw new InvalidOperationException("Poruka nema podržan spisak priloga.");
  for(int i=0;i<count;i++)
  {
   var item=items![i]??throw new InvalidOperationException("Prilog nije dostupan.");
   if(item.Quantity<=0||(item.MinQuantity>0&&item.MinQuantity!=item.Quantity)||(item.MaxQuantity>0&&item.MaxQuantity!=item.Quantity))throw new InvalidOperationException("Količina priloga nije fiksna.");
   quote.Rewards.Add(new(){Type=item.ItemType.ToString().Replace("_",""),Definition=item.ID,Quantity=item.Quantity});
  }
  snapshot.ValidateClaimPreview(reference,quote);validated=controller;return quote;
 }
 public void Send(InboxClaimQuote quote,Action success,Action<string> failure)
 {
  string stage="PREPARE_ARGUMENTS";
  try
  {
  var controller=validated??throw new InvalidOperationException("Nema kontrolera iz poslednje provere poruke.");validated=null;
  // IL2CPP Nullable<T> is a boxed value type. A C# optional null crashes
  // the generated wrapper at Il2CppObjectBaseToPtrNotNull before runtime_invoke.
  var entitlementId=new Il2CppSystem.Nullable<long>();
  var ok=DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(success);
  var fail=DelegateSupport.ConvertDelegate<Il2CppSystem.Func<ServiceError,bool>>(new Func<ServiceError,bool>(error=>{failure(error?.ResponseCode.ToString()??"UNKNOWN");return true;}));
  if(ok==null||fail==null)throw new InvalidOperationException("Callback conversion failed.");roots.Add(ok);roots.Add(fail);
  stage="NATIVE_INVOKE";
  controller.UpdateInbox(quote.InternalId,InboxAction.ACCEPT,ok,fail,entitlementId,null);
  }
  catch(Exception error){throw new InboxClaimSendException(stage,error);}
 }
}
