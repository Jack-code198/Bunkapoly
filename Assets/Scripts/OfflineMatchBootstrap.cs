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
        if (nm == null) nm = CreateTestNetworkManager();   // Play pressed straight in this scene: make one for solo testing
        if (nm == null) return;

        if (nm.IsListening) return;

        // A host migration is in progress (the players are choosing / joining a new host): never start a local solo host here,
        // it would block the real host / join and the "Restoring the match..." message would never go away.
        if (HostMigrationManager.Migrating || NetworkGameState.PendingRestore != null || HostMigrationManager.IsMigrationSession) return;

        // Training is played offline (no host): BrawlMatchManager shows the training guide only when nothing is running
        if (MatchSessionData.IsTraining && UnityEngine.SceneManagement.SceneManager.GetActiveScene().name.EndsWith("3D")) return;

        nm.NetworkConfig.ConnectionApproval = false;
        // an online room earlier in this session leaves the transport on Relay (its allocation is gone by now):
        // go back to a plain local host, or the host shuts down at once with "allocation ID not found"
        var transport = nm.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>();
        if (transport != null) transport.SetConnectionData("127.0.0.1", 7777);
        if (!nm.StartHost())
            Debug.LogError("[OfflineMatchBootstrap] StartHost failed.");
        else
            Debug.Log("[OfflineMatchBootstrap] Started a local host for solo testing.");
    }

    /// <summary>
    /// The real NetworkManager lives in the MapSelection scene and comes along from the menu. When Play is pressed directly
    /// in this scene there is none, so build a simple one here (UnityTransport + the project's DefaultNetworkPrefabs list).
    /// </summary>
    private static NetworkManager testNm;

    /// <summary>Leaving this scene: remove the test NetworkManager so the menu's own one is the only one.</summary>
    private void OnDestroy()
    {
        if (testNm == null) return;
        if (testNm.IsListening) testNm.Shutdown();
        Destroy(testNm.gameObject);
        testNm = null;
    }

    private static NetworkManager CreateTestNetworkManager()
    {
        GameObject go = new GameObject("NetworkManager (solo test)");
        go.SetActive(false);   // configure before NetworkManager wakes up
        NetworkManager nm = go.AddComponent<NetworkManager>();
        Unity.Netcode.Transports.UTP.UnityTransport transport = go.AddComponent<Unity.Netcode.Transports.UTP.UnityTransport>();
        if (nm.NetworkConfig == null) nm.NetworkConfig = new NetworkConfig();
        nm.NetworkConfig.NetworkTransport = transport;
        nm.NetworkConfig.EnableSceneManagement = true;
#if UNITY_EDITOR
        NetworkPrefabsList list = UnityEditor.AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>("Assets/DefaultNetworkPrefabs.asset");
        if (list == null)
            foreach (string g in UnityEditor.AssetDatabase.FindAssets("t:NetworkPrefabsList"))
            { list = UnityEditor.AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(UnityEditor.AssetDatabase.GUIDToAssetPath(g)); if (list != null) break; }
        if (list != null) nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(list);
#endif
        go.SetActive(true);
        testNm = nm;
        Debug.Log("[OfflineMatchBootstrap] Play was pressed in this scene (not from the menu): made a NetworkManager for solo testing.");
        return nm;
    }
}