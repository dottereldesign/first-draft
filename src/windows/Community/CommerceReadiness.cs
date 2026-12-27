namespace MusicLab;

// Offline integration contract. No provider, network client, checkout or billing
// credential is enabled by this release. A future adapter must verify receipts.
public static class CommerceReadiness
{
    public const bool CheckoutEnabled=false;
    public static readonly string[] FreeCapabilities=["explore","listen","vote","home-entry","visiting-entry","ranked-effects","local-edit","local-export"];
    public sealed record Event(string Id,string Provider,string PurchaseId,string ProfileId,string Benefit,long Revision,string State,DateTime? Expires);
    public sealed record Ownership(string Provider,string PurchaseId,string ProfileId,string Benefit,long Revision,string State,DateTime? Expires);
    public sealed class Ledger
    {
        public List<Event> Events { get; }=[];
        public List<Ownership> Ownerships { get; }=[];
        public void ReconcileVerified(Event e)
        {
            // Only the trusted adapter calls this method after receipt verification.
            if(e.Provider is not ("play" or "windows" or "sandbox")||e.State is not ("pending" or "active" or "grace" or "cancelled" or "expired" or "refunded")||string.IsNullOrWhiteSpace(e.Id)||string.IsNullOrWhiteSpace(e.ProfileId)||string.IsNullOrWhiteSpace(e.PurchaseId)||e.Benefit is not ("pro" or "host" or "cosmetics")||e.Revision<1)throw new InvalidDataException("Invalid verified entitlement event.");
            var duplicate=Events.FirstOrDefault(x=>x.Provider==e.Provider&&x.Id==e.Id);if(duplicate!=null){if(duplicate!=e)throw new InvalidDataException("A receipt event was reused with different contents.");return;}
            var old=Ownerships.FirstOrDefault(x=>x.Provider==e.Provider&&x.PurchaseId==e.PurchaseId);
            if(old!=null&&(old.ProfileId!=e.ProfileId||old.Benefit!=e.Benefit))throw new InvalidDataException("A purchase cannot move to another profile or product.");
            if(e.State is "active" or "grace" or "cancelled"&&e.Expires==null)throw new InvalidDataException("Subscription access requires an authoritative end time.");
            if(old?.Revision==e.Revision&&(old.State!=e.State||old.Expires!=e.Expires))throw new InvalidDataException("Conflicting provider revision.");
            Events.Add(e);if(old!=null&&old.Revision>=e.Revision)return;if(old!=null)Ownerships.Remove(old);Ownerships.Add(new(e.Provider,e.PurchaseId,e.ProfileId,e.Benefit,e.Revision,e.State,e.Expires));
        }
        public bool Has(string profile,string benefit,DateTime now)=>Ownerships.Any(o=>o.ProfileId==profile&&o.Benefit==benefit&&o.State is "active" or "grace" or "cancelled"&&o.Expires>now);
    }
    public static void AssertCheckoutAvailable()=>throw new InvalidOperationException("Payments are not enabled. Continue free. No payment details are collected.");
}
