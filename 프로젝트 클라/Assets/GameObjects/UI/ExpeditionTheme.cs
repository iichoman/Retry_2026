using UnityEngine;
using UnityEngine.UI;

public static class ExpeditionTheme
{
    public enum Surface { Panel, Inset, Control, Accent }

    public static readonly Color Ink = new Color(.035f,.043f,.055f,.99f);
    public static readonly Color Card = new Color(.075f,.09f,.11f,1);
    public static readonly Color Gold = new Color(.83f,.69f,.44f,1);
    public static readonly Color White = new Color(.94f,.92f,.86f,1);
    public static readonly Color Muted = new Color(.65f,.69f,.73f,1);
    public static readonly Color WornMetal = new Color(1f,.91f,.69f,1f);
    public static readonly Color DimMetal = new Color(.72f,.76f,.79f,1f);
    public static readonly Color Danger = new Color(1f,.62f,.57f,1f);

    static readonly Sprite[] frames = new Sprite[4];
    static bool framesLoaded;
    static Font font;
    public static Font Font => !Application.isPlaying ? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf") : font != null ? font : font = UnityEngine.Font.CreateDynamicFontFromOSFont(new[]{"Malgun Gothic","맑은 고딕","Apple SD Gothic Neo","Noto Sans CJK KR","Arial"},20);
    public static RectTransform Rect(string name,Transform parent,float x,float y,float w,float h)
    {
        var go=new GameObject(name,typeof(RectTransform));go.transform.SetParent(parent,false);
        var r=(RectTransform)go.transform;r.anchorMin=r.anchorMax=r.pivot=new Vector2(.5f,.5f);
        r.anchoredPosition=new Vector2(x,y);r.sizeDelta=new Vector2(w,h);return r;
    }
    public static Image Box(string name,Transform parent,float x,float y,float w,float h,Color color,bool raycast=false)
    {
        var image=Rect(name,parent,x,y,w,h).gameObject.AddComponent<Image>();
        image.sprite=Resources.Load<Sprite>("ExpeditionUI/Panel");image.type=Image.Type.Sliced;image.color=color;image.raycastTarget=raycast;return image;
    }
    public static Image Frame(string name, Transform parent, float x, float y, float w, float h,
                              Surface surface, bool raycast = false, float scale = 1f)
    {
        var image = Box(name, parent, x, y, w, h, surface == Surface.Panel ? Ink : Card, raycast);
        ApplyFrame(image, surface, scale: scale);
        return image;
    }
    public static bool ApplyFrame(Image image, Surface surface, Color? tint = null, float scale = 1f)
    {
        if (image == null) return false;
        if (!framesLoaded)
        {
            framesLoaded = true;
            foreach (var sprite in Resources.LoadAll<Sprite>("ExpeditionUI/ExpeditionFrames"))
            {
                if (System.Enum.TryParse(sprite.name, out Surface kind))
                    frames[(int)kind] = sprite;
            }
        }

        var frame = frames[(int)surface];
        if (frame == null) return false;
        if (image.sprite != frame)
        {
            image.sprite = frame;
            image.type = Image.Type.Sliced;
            if (image.TryGetComponent<GameUIGradient>(out var legacyGradient))
                legacyGradient.enabled = false;
        }
        float multiplier = (surface == Surface.Panel ? 2.6f : surface == Surface.Inset ? 4.2f : 4.5f) * scale;
        if (!Mathf.Approximately(image.pixelsPerUnitMultiplier, multiplier))
            image.pixelsPerUnitMultiplier = multiplier;
        image.color = tint ?? Color.white;
        return true;
    }
    public static void Slot(Image image, bool selected, bool equipped, bool dimmed = false)
    {
        var surface = selected ? Surface.Accent : equipped ? Surface.Control : Surface.Inset;
        var tint = selected ? Color.white : equipped ? WornMetal : dimmed ? DimMetal : Color.white;
        if (!ApplyFrame(image, surface, tint))
            image.color = selected ? new Color(.18f,.20f,.22f) : equipped ? new Color(.21f,.17f,.075f) : Card;
    }
    public static bool StyleButton(Button button, bool primary = false, Color? tint = null)
    {
        if (button == null || !ApplyFrame(button.targetGraphic as Image, primary ? Surface.Accent : Surface.Control, tint))
            return false;

        var colors = button.colors;
        colors.normalColor = new Color(.86f,.86f,.86f);
        colors.highlightedColor = new Color(1f,1f,.96f,1f);
        colors.selectedColor = colors.highlightedColor;
        colors.pressedColor = new Color(.76f,.79f,.81f);
        colors.disabledColor = new Color(.48f,.51f,.54f,.72f);
        colors.colorMultiplier = 1.16f;
        colors.fadeDuration = .09f;
        button.colors = colors;

        var label = button.GetComponentInChildren<Text>(true);
        if (label != null)
        {
            label.color = White;
            if (primary) label.fontStyle = FontStyle.Bold;
        }
        return true;
    }
    public static Text Label(string name,Transform parent,float x,float y,float w,float h,int size,Color color,string text="",TextAnchor alignment=TextAnchor.MiddleLeft)
    {
        var t=Rect(name,parent,x,y,w,h).gameObject.AddComponent<Text>();t.font=Font;t.fontSize=size;t.color=color;
        t.text=text;t.alignment=alignment;t.raycastTarget=false;t.supportRichText=false;t.horizontalOverflow=HorizontalWrapMode.Wrap;t.verticalOverflow=VerticalWrapMode.Truncate;return t;
    }
    public static Button Button(string name,Transform parent,float x,float y,float w,float h,string text,bool primary=false)
    {
        var image=Box(name,parent,x,y,w,h,primary?Gold:Card,true);var b=image.gameObject.AddComponent<Button>();b.targetGraphic=image;
        var colors=b.colors;colors.highlightedColor=new Color(1.15f,1.15f,1.15f);colors.pressedColor=new Color(.8f,.8f,.8f);colors.disabledColor=new Color(.45f,.45f,.45f,.65f);b.colors=colors;
        Label("Label",b.transform,0,0,w-20,h,18,primary?Ink:White,text,TextAnchor.MiddleCenter);
        StyleButton(b,primary);
        return b;
    }
    public static void Icon(Image image,ItemData item)
    {
        image.sprite=item!=null?item.Icon:null;image.preserveAspect=true;image.type=Image.Type.Simple;
        image.color=item==null?Color.clear:item.Icon!=null?Color.white:item.RarityColor;
    }
}
