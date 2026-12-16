using System;
using UnityEngine;
using UnityEngine.UI;
using T = ExpeditionTheme;
using Surface = ExpeditionTheme.Surface;

/// <summary>Online-only loot view. Buttons send requests; only server broadcasts change rows.</summary>
[DisallowMultipleComponent]
public sealed class ServerLootUI : MonoBehaviour
{
    [SerializeField] private Font font;
    
    private GameObject panel;
    private Text title, footer, toast, hint;
    private Button takeAll;
    private readonly RectTransform[] rows = new RectTransform[LootConst.MAX_LOOT_ENTRIES];
    private readonly Text[] labels = new Text[LootConst.MAX_LOOT_ENTRIES];
    private readonly Image[] icons = new Image[LootConst.MAX_LOOT_ENTRIES];
    private readonly Button[] buttons = new Button[LootConst.MAX_LOOT_ENTRIES];
    private readonly int[] rowHashes = new int[LootConst.MAX_LOOT_ENTRIES];
    private const float RowSpacing = 63f;
    private Action<int> take;
    private Action all;
    private Action closed;
    private float toastUntil;
    public static ServerLootUI Active { get; private set; }
    public bool IsOpen => panel != null && panel.activeSelf;
    private void Awake() => EnsureBuilt();
    public void EnsureBuilt()
    {
        if (panel != null) return;
        if (font == null) font = ExpeditionTheme.Font;
        var canvas = GetComponent<Canvas>();
        if (canvas == null) canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 180;
        var scaler = GetComponent<CanvasScaler>();
        if (scaler == null) scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1920, 1080);
        if (GetComponent<GraphicRaycaster>() == null) gameObject.AddComponent<GraphicRaycaster>();
        panel = T.Frame("Server Loot Panel", transform, 0, 0, 720, 295, Surface.Panel, true).gameObject;
        Anchor(T.Box("Rule",panel.transform,0,-94,650,1,T.Gold).rectTransform, 1);
        title = Label("Title", panel.transform, new Vector2(650, 56), new Vector2(0, -62), 28);
        Anchor(title.rectTransform, 1);
        title.fontStyle = FontStyle.Bold;
        for (int i = 0; i < labels.Length; i++)
        {
            int row = i;
            rows[i] = T.Frame("Loot Row " + i, panel.transform, 0, 0, 656, 58, Surface.Inset).rectTransform;
            Anchor(rows[i], 1);
            var icon = Rect("Icon " + i, rows[i], new Vector2(42, 42), new Vector2(-294, 0));
            icons[i] = icon.AddComponent<Image>(); icons[i].raycastTarget = false;
            labels[i] = Label("Item " + i, rows[i], new Vector2(456, 56), new Vector2(-31, 0), 17);
            buttons[i] = Button("획득", rows[i], new Vector2(88, 40), new Vector2(273, 0), () => take?.Invoke(rowHashes[row]));
            rows[i].gameObject.SetActive(false);
        }
        footer = Label("Feedback", panel.transform, new Vector2(650, 30), new Vector2(0, 89), 17);
        Anchor(footer.rectTransform, 0);
        takeAll = Button("전체 획득", panel.transform, new Vector2(240, 44), new Vector2(-150, 47), () => all?.Invoke(), true);
        Anchor((RectTransform)takeAll.transform, 0);
        var close = Button("닫기 [F / Esc]", panel.transform, new Vector2(240, 44), new Vector2(150, 47), Close);
        Anchor((RectTransform)close.transform, 0);
        toast = Label("Pickup Feedback", transform, new Vector2(900, 70), new Vector2(0, 390), 23);
        toast.alignment = TextAnchor.MiddleCenter; toast.gameObject.SetActive(false);
        hint = Label("Loot Hint", transform, new Vector2(650, 45), new Vector2(0, -390), 23);
        hint.alignment = TextAnchor.MiddleCenter; hint.gameObject.SetActive(false);
        panel.SetActive(false);
    }
    public void Open(Action<int> requestItem, Action requestAll, Action onClosed)
    {
        EnsureBuilt(); take = requestItem; all = requestAll; closed = onClosed;
        Active = this;
        panel.SetActive(true); panel.transform.SetAsLastSibling(); footer.text = "";
    }
    public void Close()
    {
        if (!IsOpen) return;
        panel.SetActive(false);
        if (Active == this) Active = null;
        var callback = closed; closed = null; callback?.Invoke();
    }
    public void Refresh(LootSpawnData data, ItemCatalog catalog, bool inRange, Func<int, bool> pending)
    {
        if (!IsOpen) return;
        int n = data.entries == null ? 0 : Mathf.Clamp(data.entryCount, 0, Mathf.Min(data.entries.Length, labels.Length));
        long value = 0;
        int visibleRows = 0;
        for (int i = 0; i < labels.Length; i++)
        {
            bool visible = i < n && data.entries[i].count > 0;
            rows[i].gameObject.SetActive(visible);
            if (!visible) continue;
            rows[i].anchoredPosition = new Vector2(0, -130 - visibleRows++ * RowSpacing);
            var entry = data.entries[i]; var item = catalog != null ? catalog.Resolve(entry.itemHash) : null;
            rowHashes[i] = entry.itemHash;
            buttons[i].interactable = inRange && item != null && !pending(entry.itemHash);
            ItemIconPresentation.Apply(icons[i], item);
            if (item == null)
            {
                labels[i].text = $"알 수 없는 아이템 ×{entry.count}";
                labels[i].color = Color.gray;
                continue;
            }
            long total = (long)item.ExtractionValue * entry.count; value += total;
            labels[i].text = $"{item.DisplayName} ×{entry.count} \n{item.RarityName}   ·   개당 {item.ExtractionValue:N0}   ·   합계 {total:N0}";
            labels[i].color = Color.Lerp(item.RarityColor, T.White, .45f);
        }
        ((RectTransform)panel.transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 232 + RowSpacing * Mathf.Max(1, visibleRows));
        string label=data.sourceMonsterId<EnvironmentClient.RewardChestSource?"보물 상자":data.sourceMonsterId<EnvironmentClient.ChestSource?"상자":"전리품";
        title.text = $"{label} · 총 가치 {value:N0}";
        takeAll.interactable = inRange && visibleRows > 0;
        if (!inRange) footer.text = "거리 초과";
    }
    public void Feedback(string message, bool success)
    {
        EnsureBuilt();
        if (IsOpen) { footer.text = message; return; }
        toast.text = message; toast.color = success ? new Color(0.5f, 1f, 0.65f) : new Color(1f, 0.7f, 0.5f);
        toastUntil = Time.unscaledTime + 3f; toast.gameObject.SetActive(true); toast.transform.SetAsLastSibling();
    }
    public void SetHint(bool visible, string text)
    {
        EnsureBuilt(); hint.gameObject.SetActive(visible && !IsOpen); if (visible) hint.text = text;
    }
    private void Update() { if (toast != null && toast.gameObject.activeSelf && Time.unscaledTime >= toastUntil) toast.gameObject.SetActive(false); }
    private void OnDestroy() { if (Active == this) Active = null; }
    private static void Anchor(RectTransform rect, float y)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, y);
    }
    private GameObject Rect(string name, Transform parent, Vector2 size, Vector2 position)
    {
        var go = new GameObject(name, typeof(RectTransform)); go.transform.SetParent(parent, false);
        var rect = (RectTransform)go.transform; rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f); rect.sizeDelta = size; rect.anchoredPosition = position;
        return go;
    }
    private Text Label(string name, Transform parent, Vector2 size, Vector2 position, int fontSize)
    {
        var t = Rect(name, parent, size, position).AddComponent<Text>(); t.font = font; t.fontSize = fontSize;
        t.color = ExpeditionTheme.White; t.alignment = TextAnchor.MiddleLeft; t.raycastTarget = false; t.supportRichText = false;
        return t;
    }
    private Button Button(string name, Transform parent, Vector2 size, Vector2 position, Action action, bool primary = false)
    {
        var button = T.Button(name, parent, position.x, position.y, size.x, size.y, name, primary);
        button.GetComponentInChildren<Text>().font = font;
        button.onClick.AddListener(() => action());
        return button;
    }
}
