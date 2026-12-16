using CalradiaAI.Contracts;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Delegates snapshot JSON serialization to the shared zero-dependency Contracts serializer,
    /// supporting both V1 (omitting roster) and V2 (including detailed roster) payloads without
    /// introducing third-party serializer assembly conflicts inside Bannerlord.
    /// </summary>
    internal static class SnapshotJsonSerializer
    {
        public static string Serialize(CampaignSnapshot snapshot)
        {
            return CampaignSnapshotSerializer.Serialize(snapshot);
        }
    }
}
