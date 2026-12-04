using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Put this on any object in the game scene (Japan / MainGame). If you press Play directly in this scene
/// (no room was created in the menu) it starts a local Host so NetworkGameState still runs.
/// When you come from the menu (host/client already listening) it does nothing.
/// Needs a NetworkManager in the scene (or one that survived from the menu).
/// </summary>
[DefaultExecutionOrder(-1000)]
public class OfflineMatchBootstrap : MonoBehaviour
{
    private void Start()
    {
        NetworkManager nm = NetworkManager.Singleton;
        if (nm == null)
        {
            Debug.LogError("[OfflineMatchBootstrap] No NetworkManager in this scene. Add a NetworkManager (with UnityTransport and your player prefab) to the scene, " +
                           "or start the game from the MapSelection scene.");
            return;
        }

        if (nm.IsListening) return;

        // A host migration is in progress (the players are choosing / joining a new host): never start a local solo host here,
        // it would block the real host / join and the "Restoring the match..." message would never go away.
        if (HostMigrationManager.Migrating || NetworkGameState.PendingRestore != null || HostMigrationManager.IsMigrationSession) return;

        nm.NetworkConfig.ConnectionApproval = false;
        if (!nm.StartHost())
            Debug.LogError("[OfflineMatchBootstrap] StartHost failed.");
        else
            Debug.Log("[OfflineMatchBootstrap] Started a local host for solo testing.");
    }
}