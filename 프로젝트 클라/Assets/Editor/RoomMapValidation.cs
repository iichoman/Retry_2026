using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Batch-only test. No connection to a running game or account store.
public static class RoomMapValidation
{
    const string Output = "Artifacts/RoomMaps/";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    static void Require(bool pass, string reason)
    {
        if (!pass) throw new InvalidOperationException(reason);
    }

    public static void Batch()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode only");
        Directory.CreateDirectory(Output);
        try
        {
            Require(Marshal.SizeOf<RoomCreateWithMap>() == 36 && Marshal.SizeOf<RoomListResult>() == 2404 &&
                Marshal.SizeOf<RoomStateData>() == 1452, "Room layout");
            Require(RoomMaps.Read<RoomStateData>(new byte[1452]) == null, "Legacy room");
            foreach (RoomMap map in new[] { RoomMap.Random, RoomMap.Stone, RoomMap.SnowCave, RoomMap.Desert, RoomMap.Volcano, RoomMap.Castle })
            {
                var req = new RoomCreateWithMap {
                    room = new RoomCreateRequest { roomName = NameCodec.Encode("시연 파티", 32) }, map = map
                };
                byte[] wire = PacketIO.MakePacket(PacketType.ROOM_CREATE_REQUEST, req);
                Require(wire.Length == 44 && BitConverter.ToInt32(wire, 40) == (int)map, "Map sent");
                var entry = new byte[2604];
                BitConverter.GetBytes((int)map).CopyTo(entry, 2404 + 49 * 4);
                Require(RoomMaps.Read<RoomListResult>(entry, 49) == map, "Map on last listing");
                if (map == RoomMap.Random) continue;
                var assign = new byte[(int)map >= (int)RoomMap.Desert ? 32 : 28];
                if ((int)map >= (int)RoomMap.Desert) assign[28] = (byte)map;
                int seed = map == RoomMap.SnowCave ? (1211 | int.MinValue) : 1211;
                Require(NetworkBootstrap.SessionBiome(assign, seed) == (DungeonBiome)map, "Session map");
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var go = new GameObject("Lobby test");
            var net = go.AddComponent<NetworkBootstrap>();
            var identity = go.AddComponent<LocalIdentity>();
            identity.SetPlayerName("시연");
            identity.SetLocalClientId(7);
            typeof(NetworkBootstrap).GetProperty("Identity").SetValue(net, identity);
            var ui = go.AddComponent<LobbyUI>();
            var type = typeof(LobbyUI);
            void Call(string name, params object[] args) => type.GetMethod(name, Private).Invoke(ui, args);
            T Field<T>(string name) => (T)type.GetField(name, Private).GetValue(ui);
            type.GetField("bootstrap", Private).SetValue(ui, net);
            type.GetField("font", Private).SetValue(ui, Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
            Call("BuildCanvas");
            Call("BuildAllScreens");
            Call("OnClickOpenCreate");
            var canvas = Field<Canvas>("canvas");
            var panel = Field<GameObject>("mapOptions");
            var toggle = Field<Text>("advancedLabel").GetComponentInParent<Button>(true);
            Require(!panel.activeSelf && Field<RoomMap>("selectedMap") == RoomMap.Random, "Initial choice");
            toggle.onClick.Invoke();
            Require(panel.activeSelf, "Advanced not expanded");
            var choices = Field<Button[]>("mapButtons");
            Require(choices.Length == 6, "Choices");
            for (int i = 0; i < choices.Length; ++i)
            {
                choices[i].onClick.Invoke();
                var pictures = choices[i].GetComponentsInChildren<RawImage>(true);
                Require(pictures.Length == (i == 0 ? 5 : 1), "Missing preview " + i);
                foreach (var picture in pictures)
                    Require(picture.texture && !picture.raycastTarget &&
                        (i == 0 || picture.texture.name == ((RoomMap)(i-1)).ToString()), "Map card " + i);
                Require((int)Field<RoomMap>("selectedMap") == i - 1, "Selected map index");
            }
            choices[2].onClick.Invoke();
            Capture(canvas, "Create");
            toggle.onClick.Invoke();
            Require(!panel.activeSelf && Field<Text>("mapSummary").text.Contains("얼음 동굴"), "Collapsed choice");
            Call("OnClickOpenCreate");
            Require(Field<RoomMap>("selectedMap") == RoomMap.Random && !panel.activeSelf, "Reset choice");

            Call("OnClickFind");
            var list = new byte[2604];
            BitConverter.GetBytes(6).CopyTo(list, 0);
            for (int i = 0; i < 6; ++i)
            {
                int offset = 4 + i * 48;
                for (int j = 0; j < 4; j++)
                    BitConverter.GetBytes(new[] { 21+i, 7+i, 1+i, 30 }[j]).CopyTo(list, offset + 4*j);
                NameCodec.Encode("시연 파티 " + (i+1), 32).CopyTo(list, offset + 16);
                BitConverter.GetBytes(i-1).CopyTo(list, 2404 + 4*i);
            }
            Call("OnLobbyPacket", PacketType.ROOM_LIST_RESULT, list);
            var content = Field<GameObject>("listContent").transform;
            Require(content.childCount == 6 && content.GetChild(4).Find("Map").GetComponent<Text>().text == "화산" && content.GetChild(5).Find("Map").GetComponent<Text>().text == "천공의 성", "Listing label");
            Capture(canvas, "Find");
            var state = new byte[1456];
            BitConverter.GetBytes(21).CopyTo(state, 0);
            BitConverter.GetBytes(7).CopyTo(state, 4);
            BitConverter.GetBytes(1).CopyTo(state, 1452);
            Call("OnLobbyPacket", (PacketType)LobbyPacketType.ROOM_STATE, state);
            Require(Field<Text>("waitingMapLabel").text.Contains("얼음 동굴"), "Waiting label");
            Capture(canvas, "Waiting");
            UnityEngine.Object.DestroyImmediate(go);
            File.WriteAllText(Output + "validation.txt", "PASS create / advanced / reset / list / waiting / packet layouts / session biomes");
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            File.WriteAllText(Output + "validation.txt", "FAIL " + e);
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }
    }

    static void Capture(Canvas canvas, string name)
    {
        var camera = new GameObject("UI preview").AddComponent<Camera>();
        var rt = RenderTexture.GetTemporary(1920, 1080, 24);
        var old = RenderTexture.active;
        var pixels = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = rt;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.09f,.1f,.11f);
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.scaleFactor = 1;
            Canvas.ForceUpdateCanvases();
            camera.Render();
            RenderTexture.active = rt;
            pixels.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            pixels.Apply();
            File.WriteAllBytes(Output + name + ".png", pixels.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active = old;
            canvas.worldCamera = null;
            camera.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(camera.gameObject);
            UnityEngine.Object.DestroyImmediate(pixels);
            RenderTexture.ReleaseTemporary(rt);
        }
    }
}
