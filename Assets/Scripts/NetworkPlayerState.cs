using TMPro;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Optional per-player network object (seat colour, 3D model variant, name label above the piece).
/// Seat assignment comes from NetworkGameState (same seat order everywhere); name / model / avatar come from RoomPlayerState.
/// </summary>
public class NetworkPlayerState : NetworkBehaviour
{
    public static readonly Color[] SeatColors = new Color[]
    {
        new Color(0.90f, 0.25f, 0.25f, 1f), // Seat 0: Red
        new Color(0.20f, 0.55f, 0.95f, 1f), // Seat 1: Blue
        new Color(0.20f, 0.78f, 0.38f, 1f), // Seat 2: Green
        new Color(0.95f, 0.75f, 0.15f, 1f)  // Seat 3: Yellow
    };

    [Header("Optional UI & Avatar Binding")]
    public TMP_Text nameLabel;
    public Image avatarImage;
    public Sprite[] avatarSprites;
    public GameObject[] characterModelVariants;

    public NetworkVariable<int> SeatIndex = new NetworkVariable<int>(
        -1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    public NetworkVariable<Color> PlayerColor = new NetworkVariable<Color>(
        Color.white, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        if (IsServer && SeatIndex.Value < 0)
        {
            int seat = (int)(OwnerClientId % 4);
            ServerAssignSeat(seat);
        }

        SeatIndex.OnValueChanged += OnAnyIntChanged;
        PlayerColor.OnValueChanged += OnAnyColorChanged;
        RoomPlayerState.OnAnyPlayerStateUpdated += ApplyVisuals;

        ApplyVisuals();
    }

    public override void OnNetworkDespawn()
    {
        SeatIndex.OnValueChanged -= OnAnyIntChanged;
        PlayerColor.OnValueChanged -= OnAnyColorChanged;
        RoomPlayerState.OnAnyPlayerStateUpdated -= ApplyVisuals;
        base.OnNetworkDespawn();
    }

    /// <summary>Server only: called by NetworkGameState once the real seat order is known.</summary>
    public void ServerAssignSeat(int seat)
    {
        if (!IsServer) return;
        SeatIndex.Value = seat;
        NetworkGameState g = NetworkGameState.Instance;
        PlayerColor.Value = g != null ? g.GetSeatColor(seat) : SeatColors[Mathf.Abs(seat) % SeatColors.Length];
    }

    private void OnAnyIntChanged(int _, int __) => ApplyVisuals();
    private void OnAnyColorChanged(Color _, Color __) => ApplyVisuals();

    private void ApplyVisuals()
    {
        RoomPlayerState room = RoomPlayerState.FindForClient(OwnerClientId);
        string displayName = room != null ? room.NetworkPlayerName.Value.ToString() : $"Player_{OwnerClientId}";
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs != null && SeatIndex.Value >= 0)
        {
            string seatName = gs.GetSeatName(SeatIndex.Value);
            if (!string.IsNullOrEmpty(seatName)) displayName = seatName;
        }

        if (nameLabel != null)
        {
            nameLabel.text = displayName;
            nameLabel.color = PlayerColor.Value;
        }

        if (avatarImage != null)
        {
            Sprite synced = RoomPlayerState.GetSyncedAvatarForClient(OwnerClientId);
            if (IsOwner)
            {
                Sprite local = MatchSessionData.GetAvatarSprite();
                if (local != null) synced = local;
            }

            if (synced != null)
            {
                avatarImage.sprite = synced;
                avatarImage.color = Color.white;
            }
            else if (avatarSprites != null && avatarSprites.Length > 0 && room != null)
            {
                int idx = Mathf.Clamp(room.NetworkAvatarIndex.Value, 0, avatarSprites.Length - 1);
                if (avatarSprites[idx] != null)
                {
                    avatarImage.sprite = avatarSprites[idx];
                    avatarImage.color = Color.white;
                }
            }
        }

        if (characterModelVariants != null && characterModelVariants.Length > 0 && room != null)
        {
            int activeIdx = Mathf.Clamp(room.NetworkModelIndex.Value, 0, characterModelVariants.Length - 1);
            for (int i = 0; i < characterModelVariants.Length; i++)
                if (characterModelVariants[i] != null) characterModelVariants[i].SetActive(i == activeIdx);
        }

        foreach (var rend in GetComponentsInChildren<Renderer>(true))
        {
            if (rend != null && rend.sharedMaterial != null && rend.sharedMaterial.HasProperty("_Color"))
                rend.material.color = PlayerColor.Value;
        }
    }
}