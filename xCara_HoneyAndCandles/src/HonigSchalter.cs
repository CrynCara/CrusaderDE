// "Honig nicht essen" je Spieler – mehrspielersicher über eine stabile, authentifizierte APIShared-Chore.
//
// Warum nicht der Vanilla-Weg: ButtonSetEdibleCommand(4) → GameAction SetFoodEaten → Chore 35 → FUN_1800d57f0 schreibt
// 0x2280 + 4·2 ohne Grenzprüfung (Flags-Feld hat nur 4 Shorts) und foodNotEdible[4] wirft managed IndexOutOfRange
// (<doc> §5). Deshalb eigene Route:
//   Route  Besitzer xcara.bienenstockde, Name "honey-edible", Protokoll 1, Transport authentifizierte Chore
//          (THIRD_PARTY_GUIDE.md "Stable network channels"/"Authenticated Chore channel", APIShared ≥ 0.79.4).
//   Paket  { Protocol = 1, Forbid } – gewünschter Zustand, kein blindes Umschalten; der Spieler ist der von APIShared
//          aus dem nativen Pending-Slot verifizierte Absender (nie aus dem Paket).
//   Ablauf Klick (Unity) → Send → native Befehlswarteschlange → im Simulationsschritt auf allen Peers (auch beim
//          Sender) Execute → HonigEssen.SetForbidden. Im Einzelspieler läuft dieselbe Warteschlange.
//   Einigkeit IsEnabled = HonigEssen.IsActive (Bereitschaft + SimulationAgreement "honey-food-v2-…", auf allen Peers
//          gleich); ValidateReceive prüft nur Paket/Absender (deterministisch). Die Route wird immer registriert, auch
//          wenn Honig hier aus ist (APIShared verlangt gleiche Routen auf allen Peers vor dem Start).
// Gespeichert wird der Schalter im Spielstand-Eintrag von HonigEssen ("forbidden").
using System;
using APIShared;
using APIShared.Networking;
using MessagePack;
using MessagePack.Formatters;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class HonigSchalter
    {
        internal const string RouteName = "honey-edible";
        internal const ushort Protocol = 1;

        private static StableAuthenticatedChoreChannel<HoneyEdiblePacket> _channel;
        internal static bool IsRegistered => _channel != null;

        /// <summary>Einmal auf dem Unity-Thread nach LibraryLoaded und APIShared-Bereitschaft, vor jeder Lobby.</summary>
        internal static void Register(ModApiClient api)
        {
            if (_channel != null) return;
            try
            {
                _channel = api.Network.RegisterStableAuthenticatedChore<HoneyEdiblePacket>(RouteName, Protocol, Execute,
                    new AuthenticatedChoreChannelOptions<HoneyEdiblePacket>
                    {
                        IsEnabled = () => HonigEssen.IsActive,
                        ValidatePayload = p => p != null && p.Protocol == Protocol,
                        ValidateReceive = m => m.SenderPlayerId >= 1 && m.SenderPlayerId <= 8,
                        Diagnostic = d => Plugin.Log.LogWarning("Honig-Schalter (Chore): " + d?.Reason),
                    });
                Plugin.Log.LogInfo($"Honig-Schalter: Chore-Route '{RouteName}' v{Protocol} registriert (max. {_channel.MaximumBodyBytes} Byte).");
            }
            catch (Exception e)
            {
                _channel = null;
                Plugin.Log.LogError("Honig-Schalter: Chore-Route nicht registriert – \"Honig nicht essen\" ist nicht bedienbar: " + e.Message);
            }
        }

        // Simulation, alle Peers, im selben Schritt. Keine Unity/Noesis-Zugriffe, kein Log (THIRD_PARTY_GUIDE.md).
        private static void Execute(AuthenticatedChoreMessage<HoneyEdiblePacket> message) =>
            HonigEssen.SetForbidden(message.SenderPlayerId, message.Packet.Forbid);

        /// <summary>Unity-Thread. Fordert für den lokal gesteuerten Spieler den Zustand an; wirkt erst, wenn die Chore
        /// im Simulationsschritt ausgeführt wurde.</summary>
        internal static bool TryRequest(bool forbid, out string reason)
        {
            if (_channel == null) { reason = "Chore-Route nicht registriert."; return false; }
            if (!HonigEssen.IsActive) { reason = "Honig essen ist in dieser Mission nicht aktiv."; return false; }
            NetworkSendResult result = _channel.Send(new HoneyEdiblePacket { Protocol = Protocol, Forbid = forbid });
            reason = result.Reason;
            return result.Submitted;
        }
    }

    /// <summary>Requests for the "don't eat honey" switch (used by the UI and by the acceptance plugin).
    /// Unity thread only; the effect follows when the synchronized Chore executes (normally within a few ticks).</summary>
    public static class HoneyCommands
    {
        /// <summary>Requests the desired state for the locally controlled player: <paramref name="forbid"/> = true
        /// means "don't eat honey". Returns whether the Chore was submitted locally (not that it executed).</summary>
        public static bool TryRequestHoneyForbidden(bool forbid, out string reason) => HonigSchalter.TryRequest(forbid, out reason);
    }

    /// <summary>Wire packet of the "honey-edible" route (protocol 1). Do not change the layout without a new protocol.</summary>
    [MessagePackObject]
    [MessagePackFormatter(typeof(HoneyEdiblePacketFormatter))]
    public sealed class HoneyEdiblePacket
    {
        /// <summary>Always 1.</summary>
        [Key(0)] public int Protocol;
        /// <summary>Desired state: true = don't eat honey.</summary>
        [Key(1)] public bool Forbid;
    }

    /// <summary>Explicit formatter (APIShared requires one): array [Protocol, Forbid].</summary>
    public sealed class HoneyEdiblePacketFormatter : IMessagePackFormatter<HoneyEdiblePacket>
    {
        /// <inheritdoc />
        public void Serialize(ref MessagePackWriter writer, HoneyEdiblePacket value, MessagePackSerializerOptions options)
        {
            if (value == null) { writer.WriteNil(); return; }
            writer.WriteArrayHeader(2);
            writer.Write(value.Protocol);
            writer.Write(value.Forbid);
        }

        /// <inheritdoc />
        public HoneyEdiblePacket Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
        {
            if (reader.TryReadNil()) return null;
            int count = reader.ReadArrayHeader();
            var packet = new HoneyEdiblePacket();
            for (int i = 0; i < count; i++)
            {
                switch (i)
                {
                    case 0: packet.Protocol = reader.ReadInt32(); break;
                    case 1: packet.Forbid = reader.ReadBoolean(); break;
                    default: reader.Skip(); break;
                }
            }
            return packet;
        }
    }
}
