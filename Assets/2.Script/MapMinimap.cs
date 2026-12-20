using UnityEngine;
using UnityEngine.UI;

// A north-up view of the nearby generated rooms and corridors.
public class MapMinimap : MonoBehaviour
{
    const int PixelsPerCell = 8;
    const float PanelSize = 206f;
    const float VisibleCells = 8f;
    static readonly Color32 Background = new Color32(12, 20, 26, 255);
    static readonly Color32 Corridor = new Color32(48, 69, 75, 255);
    static readonly Color32 Room = new Color32(82, 104, 111, 255);
    static readonly Color32 Wall = new Color32(177, 198, 198, 255);

    int[,] cells;
    byte[,] openEdges;
    float tileSize;
    Canvas canvas;
    Texture2D texture;
    RawImage image;
    RectTransform[] markers = new RectTransform[5];
    RectTransform[] pingMarkers = new RectTransform[5];

    public void SetLayout(int[,] source, byte[,] edges, float worldTileSize)
    {
        ClearLayout();
        if (source == null || edges == null || worldTileSize <= 0f ||
            source.GetLength(0) != edges.GetLength(0) ||
            source.GetLength(1) != edges.GetLength(1)) return;
        cells = (int[,])source.Clone();
        openEdges = (byte[,])edges.Clone();
        tileSize = worldTileSize;
        BuildTexture();
        CreateUI();
    }

    public void ClearLayout()
    {
        cells = null;
        openEdges = null;
        if (canvas != null) Destroy(canvas.gameObject);
        if (texture != null) Destroy(texture);
        canvas = null;
        texture = null;
        image = null;
        markers = new RectTransform[5];
        pingMarkers = new RectTransform[5];
    }

    void OnDestroy() { ClearLayout(); }

    void Update()
    {
        if (canvas == null || cells == null) return;
        NetworkClient network = NetworkClient.Instance;
        bool visible = network != null && (network.offlineMode || network.GameStarted) &&
            (ClueManager.instance == null || !ClueManager.instance.IsEnding);
        canvas.enabled = visible;
        if (!visible) return;

        int size = cells.GetLength(0);
        float worldSize = size * tileSize;
        Transform localPlayer = network.localPlayerTransform;
        if (localPlayer == null) return;
        Vector3 localPosition = localPlayer.position;
        float viewFraction = Mathf.Min(1f, VisibleCells / size);
        float viewX = Mathf.Clamp(localPosition.x / worldSize + 0.5f - viewFraction * 0.5f,
            0f, 1f - viewFraction);
        float viewZ = Mathf.Clamp(localPosition.z / worldSize + 0.5f - viewFraction * 0.5f,
            0f, 1f - viewFraction);
        image.uvRect = new Rect(viewX, viewZ, viewFraction, viewFraction);
        for (int id = 1; id < markers.Length; id++)
        {
            Transform player = network.GetPlayerTransform(id);
            bool show = player != null && player.gameObject.activeInHierarchy &&
                (network.offlineMode ? player == network.localPlayerTransform : true);
            if (!show) { markers[id].gameObject.SetActive(false); continue; }
            Vector3 pos = player.position;
            float x = (pos.x / worldSize + 0.5f - viewX) / viewFraction;
            float z = (pos.z / worldSize + 0.5f - viewZ) / viewFraction;
            // A teammate outside the local view remains available in the distance HUD.
            show = x >= 0f && x <= 1f && z >= 0f && z <= 1f;
            markers[id].gameObject.SetActive(show);
            if (!show) continue;
            markers[id].anchorMin = markers[id].anchorMax = new Vector2(
                Mathf.Clamp(x, 0.025f, 0.975f), Mathf.Clamp(z, 0.025f, 0.975f));
            markers[id].anchoredPosition = Vector2.zero;
            markers[id].GetComponent<Image>().color = id == network.playerId ?
                new Color(0.25f, 1f, 0.78f) : new Color(1f, 0.72f, 0.29f);
        }
        for (int id = 1; id < pingMarkers.Length; id++)
        {
            RectTransform marker = pingMarkers[id];
            if (TeamPingUI.Instance == null ||
                !TeamPingUI.Instance.TryGetActive(id, out int kind, out Vector3 pos))
            { marker.gameObject.SetActive(false); continue; }
            float x = (pos.x / worldSize + 0.5f - viewX) / viewFraction;
            float z = (pos.z / worldSize + 0.5f - viewZ) / viewFraction;
            marker.gameObject.SetActive(true);
            // Pins outside the local map remain at its edge to indicate direction.
            marker.anchorMin = marker.anchorMax = new Vector2(
                Mathf.Clamp(x, .035f, .965f), Mathf.Clamp(z, .035f, .965f));
            marker.anchoredPosition = Vector2.zero;
            marker.GetComponent<Image>().color = TeamPingUI.ColorFor(kind);
        }
    }

    void BuildTexture()
    {
        int size = cells.GetLength(0);
        int pixels = size * PixelsPerCell;
        texture = new Texture2D(pixels, pixels, TextureFormat.RGBA32, false);
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;
        Color32[] colors = new Color32[pixels * pixels];
        for (int x = 0; x < size; x++)
        for (int z = 0; z < size; z++)
        {
            int cell = cells[x, z];
            Color32 fill = cell == 2 ? Room : cell == 1 || cell == 3 ? Corridor : Background;
            for (int px = 0; px < PixelsPerCell; px++)
            for (int pz = 0; pz < PixelsPerCell; pz++)
            {
                bool wall = cell != 0 &&
                    ((px == 0 && IsWall(x, z, x - 1, z)) ||
                     (px == PixelsPerCell - 1 && IsWall(x, z, x + 1, z)) ||
                     (pz == 0 && IsWall(x, z, x, z - 1)) ||
                     (pz == PixelsPerCell - 1 && IsWall(x, z, x, z + 1)));
                colors[(z * PixelsPerCell + pz) * pixels + x * PixelsPerCell + px] = wall ? Wall : fill;
            }
        }
        texture.SetPixels32(colors);
        texture.Apply(false, true);
    }

    bool IsWall(int x, int z, int nx, int nz)
    {
        if (nx < 0 || nz < 0 || nx >= cells.GetLength(0) || nz >= cells.GetLength(1)) return true;
        if (cells[nx, nz] == 0) return true;
        byte direction = nx > x ? (byte)2 : nx < x ? (byte)8 : nz > z ? (byte)1 : (byte)4;
        return (openEdges[x, z] & direction) == 0;
    }

    void CreateUI()
    {
        GameObject root = new GameObject("Map Minimap", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, gameObject.scene);
        canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 19;
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1440, 810);
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform panel = new GameObject("Minimap panel", typeof(RectTransform), typeof(Image))
            .GetComponent<RectTransform>();
        panel.SetParent(root.transform, false);
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(1, 0);
        panel.anchoredPosition = new Vector2(-20, 20);
        panel.sizeDelta = new Vector2(PanelSize, PanelSize);
        Image background = panel.GetComponent<Image>();
        background.color = new Color(0.025f, 0.045f, 0.065f, 0.94f);
        background.raycastTarget = false;

        RectTransform mapRect = new GameObject("Map", typeof(RectTransform), typeof(RawImage))
            .GetComponent<RectTransform>();
        mapRect.SetParent(panel, false);
        mapRect.anchorMin = mapRect.anchorMax = mapRect.pivot = new Vector2(0.5f, 0.5f);
        mapRect.anchoredPosition = Vector2.zero;
        mapRect.sizeDelta = new Vector2(PanelSize - 12, PanelSize - 12);
        image = mapRect.GetComponent<RawImage>();
        image.texture = texture;
        image.raycastTarget = false;

        for (int id = 1; id < markers.Length; id++)
        {
            RectTransform marker = new GameObject("Player " + id, typeof(RectTransform), typeof(Image))
                .GetComponent<RectTransform>();
            marker.SetParent(mapRect, false);
            marker.sizeDelta = new Vector2(9, 9);
            marker.pivot = new Vector2(0.5f, 0.5f);
            Image dot = marker.GetComponent<Image>();
            dot.color = Color.white;
            dot.raycastTarget = false;
            markers[id] = marker;
            marker.gameObject.SetActive(false);
        }
        for (int id = 1; id < pingMarkers.Length; id++)
        {
            RectTransform marker = new GameObject("Team ping " + id, typeof(RectTransform), typeof(Image))
                .GetComponent<RectTransform>();
            marker.SetParent(mapRect, false);
            marker.sizeDelta = new Vector2(12,12);
            marker.localRotation = Quaternion.Euler(0,0,45);
            marker.GetComponent<Image>().raycastTarget = false;
            pingMarkers[id] = marker;
            marker.gameObject.SetActive(false);
        }
        canvas.enabled = false;
    }
}
