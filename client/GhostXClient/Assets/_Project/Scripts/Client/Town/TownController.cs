using System.Collections.Generic;
using GhostX.Client.Net;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 마을 씬 (설계 §3-5 (A)(B)): NetPump 가 받아 둔 S2C_EnterMap 으로 나와 주변 개체를 만들고 C2S_MapReady.
    /// 이후 Spawn/Despawn/MoveBatch/MoveCorrect/Chat/Notice 를 처리.
    /// 원작 맵 조립(L2)은 아직 — 씬은 임시 평지.
    /// </summary>
    public sealed class TownController : MonoBehaviour
    {
        [Header("씬 만들기 메뉴가 채움")]
        public Shader ToonShader;
        public GameObject MalePrefab;
        public GameObject FemalePrefab;
        public FollowCamera FollowCam;
        public TownHud Hud;

        LocalPlayer _me;
        readonly Dictionary<long, RemoteEntity> _others = new Dictionary<long, RemoteEntity>();
        Transform _entityRoot;

        void Start()
        {
            var pump = NetPump.Instance;
            var enter = pump.PendingEnter;
            if (enter == null)
            {
                // 에디터에서 Town 씬을 바로 Play 한 경우
                NetPump.LastNotice = "로그인부터 해 주세요 (Boot 씬에서 시작).";
                UnityEngine.SceneManagement.SceneManager.LoadScene(NetPump.BootScene);
                return;
            }
            _entityRoot = new GameObject("Entities").transform;

            // 나
            var self = enter.Self;
            var view = CharacterView.Create($"Me {self.Name}", self, MalePrefab, FemalePrefab, ToonShader, _entityRoot);
            view.transform.SetPositionAndRotation(new Vector3(self.X, 0f, self.Z), CharacterView.DirToRotation(self.Dir));
            _me = view.gameObject.AddComponent<LocalPlayer>();
            _me.View = view;
            _me.CameraTransform = FollowCam != null ? FollowCam.transform : null;
            _me.MoveSpeed = ClientData.MoveSpeed(self.FamilyId);
            _me.InputBlocked = () => Hud != null && Hud.IsTyping;
            if (FollowCam != null) FollowCam.Target = view.transform;

            if (Hud != null)
            {
                Hud.Cam = FollowCam != null ? FollowCam.Cam : Camera.main;
                Hud.OnSendChat = text => pump.Send(new C2S_Chat { Channel = ChatChannel.World, Text = text });
                Hud.AddTag(view, self: true);
                Hud.SetInfo($"{self.Name} · Lv.{self.Level} · {ClientData.FamilyName(self.FamilyId)} · 맵 {enter.MapId}");
                Hud.AddNotice("마을에 들어왔습니다. WASD 이동 · Enter 채팅");
            }

            foreach (var e in enter.Entities) Spawn(e);

            pump.Handler = Handle;
            pump.PendingEnter = null;
            pump.Send(new C2S_MapReady { MapId = enter.MapId });
        }

        void OnDestroy()
        {
            var pump = NetPump.Existing;
            if (pump != null && pump.Handler == (System.Action<object>)Handle) pump.Handler = null;
        }

        void Handle(object msg)
        {
            switch (msg)
            {
                case S2C_EntitySpawn s:
                    Spawn(s.Entity);
                    break;
                case S2C_EntityDespawn d:
                    if (_others.TryGetValue(d.EntityId, out var r))
                    {
                        Hud?.RemoveTag(r.View);
                        Destroy(r.gameObject);
                        _others.Remove(d.EntityId);
                    }
                    break;
                case S2C_EntityMoveBatch b:
                    foreach (var m in b.Moves)
                        if (_others.TryGetValue(m.EntityId, out var o)) o.Push(m.X, m.Z, m.Dir, m.State);
                    break;
                case S2C_MoveCorrect c:
                    _me?.Correct(c);
                    break;
                case S2C_ChatBroadcast chat:
                    Hud?.AddChat(chat);
                    break;
                case S2C_SystemNotice n:
                    Hud?.AddNotice(n.Text);
                    break;
            }
        }

        void Spawn(EntityInfo e)
        {
            if (e.Kind != EntityKind.Player) return;   // 몬스터·NPC 는 W9
            if (_others.ContainsKey(e.EntityId)) return;
            var view = CharacterView.Create($"Player {e.Name}", e, MalePrefab, FemalePrefab, ToonShader, _entityRoot);
            var r = view.gameObject.AddComponent<RemoteEntity>();
            r.View = view;
            r.Init(e);
            _others[e.EntityId] = r;
            Hud?.AddTag(view, self: false);
        }
    }
}
