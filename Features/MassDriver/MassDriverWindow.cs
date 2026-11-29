using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DSPMechDawn.Features.MassDriver
{
    /// <summary>
    /// 〔0.4.1〕2706 质量驱动器的窗口补丁（用户第 12 项）：
    ///   - 在弹射器窗口里显示**当前货物 / 帆数 / 已选目标**；
    ///   - 两个按钮切换「目标星球（本星系）→ 目标物流塔（该星球上的 ILS）」，选择结果写进
    ///     `DriverState.TargetPlanetId / TargetStationId`（`MassDriverCore.FindTargetStation` 会优先使用）；
    ///   - 选中的塔不存在/不收这种货时自动回退到原来的「同星系最近可用塔」。
    ///
    /// 说明：2706 复用原版弹射器组件，所以窗口也是原版 `UIEjectorWindow`；这里只**追加**控件，
    /// 不改原版布局。控件由窗口自带的 `stateText` / `applyPlanetBtn` 克隆，字体与样式自动一致。
    /// </summary>
    internal static class MassDriverWindow
    {
        private const int DriverProtoId = 2706;

        private static UnityEngine.UI.Text _cargoText;
        private static UIButton _planetBtn;
        private static UIButton _stationBtn;
        private static goCache _cache;

        private struct goCache
        {
            public UIEjectorWindow window;
            public int entityId;
        }

        [HarmonyPatch(typeof(UIEjectorWindow), "_OnUpdate")]
        internal static class OnUpdatePatch
        {
            [HarmonyPostfix]
            private static void Postfix(UIEjectorWindow __instance)
            {
                try
                {
                    Refresh(__instance);
                }
                catch (Exception ex)
                {
                    if (_cache.window == null)
                    {
                        Plugin.Log.LogWarning("[MassDriver] 窗口补丁异常（已隔离）：" + ex.Message);
                    }
                }
            }
        }

        private static void Refresh(UIEjectorWindow win)
        {
            int entityId = 0;
            DriverState st = null;
            if (!Resolve(win, out entityId, out st))
            {
                Hide();
                return;
            }
            EnsureWidgets(win);
            ApplyVanillaVisibility(win, true);
            if (_cargoText == null)
            {
                return;
            }
            _cache = new goCache { window = win, entityId = entityId };
            _cargoText.gameObject.SetActive(true);

            string cargo = st.CargoItemId > 0
                ? MassDriverConsts.ItemName(st.CargoItemId) + " ×" + st.CargoCount
                : "（空）";
            string target = st.TargetPlanetId > 0 ? PlanetName(st.TargetPlanetId) : "自动（同星系最近）";
            string station = st.TargetStationId > 0 ? ("#" + st.TargetStationId) : "自动";
            _cargoText.text = string.Format(
                "货物：{0}    帆：{1}/{2}    目标：{3} / 塔 {4}",
                cargo, st.SailCount, MassDriverConsts.SailPerShot, target, station);

            if (_planetBtn != null)
            {
                _planetBtn.gameObject.SetActive(true);
                SetLabel(_planetBtn, "切换目标星球：" + target);
            }
            if (_stationBtn != null)
            {
                _stationBtn.gameObject.SetActive(true);
                SetLabel(_stationBtn, "切换目标物流塔：" + station);
            }
        }

        private static bool Resolve(UIEjectorWindow win, out int entityId, out DriverState st)
        {
            entityId = 0;
            st = null;
            if (win == null || !win.active)
            {
                return false;
            }
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                return false;
            }
            int ejectorId = win.ejectorId;
            PlanetFactory factory = planet.factory;
            if (ejectorId <= 0 || factory.factorySystem == null || factory.factorySystem.ejectorPool == null
                || ejectorId >= factory.factorySystem.ejectorPool.Length)
            {
                return false;
            }
            EjectorComponent ej = factory.factorySystem.ejectorPool[ejectorId];
            if (ej.id != ejectorId || ej.entityId <= 0)
            {
                return false;
            }
            entityId = ej.entityId;
            if (factory.entityPool == null || entityId >= factory.entityPool.Length
                || factory.entityPool[entityId].protoId != DriverProtoId)
            {
                return false;
            }
            return MassDriverCore.TryGetState(factory, entityId, out st) && st != null;
        }

        /// <summary>2706 时隐藏原版"自动轨道/注入轨道/应用全星球"（对质量驱动器无意义）；切回原版弹射器时恢复。</summary>
        private static void ApplyVanillaVisibility(UIEjectorWindow win, bool driver)
        {
            if (win == null)
            {
                return;
            }
            SetVisible(win.orbitPicker != null ? win.orbitPicker.gameObject : null, !driver);
            SetVisible(win.applyPlanetBtn != null ? win.applyPlanetBtn.gameObject : null, !driver);
            SetVisible(win.autoOrbitSwitch != null ? win.autoOrbitSwitch.gameObject : null, !driver);
        }

        private static void SetVisible(GameObject go, bool visible)
        {
            if (go != null && go.activeSelf != visible)
            {
                go.SetActive(visible);
            }
        }

        private static void Hide()
        {
            if (_cache.window != null)
            {
                ApplyVanillaVisibility(_cache.window, false);
            }
            if (_cargoText != null)
            {
                _cargoText.gameObject.SetActive(false);
            }
            if (_planetBtn != null)
            {
                _planetBtn.gameObject.SetActive(false);
            }
            if (_stationBtn != null)
            {
                _stationBtn.gameObject.SetActive(false);
            }
        }

        private static void EnsureWidgets(UIEjectorWindow win)
        {
            if (_cargoText != null && _planetBtn != null && _stationBtn != null)
            {
                return;
            }
            if (win.stateText == null || win.applyPlanetBtn == null)
            {
                return;
            }
            // 货物文本：克隆状态文本，锚到窗口顶部（固定位置，不再跟着原版控件挤在一起）
            if (_cargoText == null)
            {
                GameObject go = UnityEngine.Object.Instantiate(win.stateText.gameObject, win.stateText.transform.parent);
                go.name = "MechDawnCargoText";
                _cargoText = go.GetComponent<UnityEngine.UI.Text>();
                if (_cargoText != null)
                {
                    Component localizer = _cargoText.GetComponent("Localizer");
                    if (localizer != null)
                    {
                        UnityEngine.Object.Destroy(localizer);
                    }
                    _cargoText.text = string.Empty;
                    _cargoText.color = new Color(1f, 0.86f, 0.55f, 1f);
                    _cargoText.horizontalOverflow = HorizontalWrapMode.Overflow;
                    PlaceTop(_cargoText.rectTransform, win.windowTrans, new Vector2(16f, -58f), new Vector2(430f, 22f));
                }
            }
            // 两个按钮：锚到窗口左下角，竖排在底部（避开原版「注入轨道 / 应用全星球」控件）
            if (_planetBtn == null)
            {
                _planetBtn = CloneButton(win, "MechDawnPlanetBtn", OnPlanetClicked);
                if (_planetBtn != null)
                {
                    PlaceBottom(_planetBtn.GetComponent<RectTransform>(), win.windowTrans, new Vector2(16f, 46f), new Vector2(360f, 30f));
                }
            }
            if (_stationBtn == null)
            {
                _stationBtn = CloneButton(win, "MechDawnStationBtn", OnStationClicked);
                if (_stationBtn != null)
                {
                    PlaceBottom(_stationBtn.GetComponent<RectTransform>(), win.windowTrans, new Vector2(16f, 10f), new Vector2(360f, 30f));
                }
            }
        }

        /// <summary>把控件锚到父矩形左上角（固定像素偏移 + 固定尺寸）。</summary>
        private static void PlaceTop(RectTransform rt, RectTransform parent, Vector2 pos, Vector2 size)
        {
            if (rt == null || parent == null)
            {
                return;
            }
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        /// <summary>把控件锚到父矩形左下角。</summary>
        private static void PlaceBottom(RectTransform rt, RectTransform parent, Vector2 pos, Vector2 size)
        {
            if (rt == null || parent == null)
            {
                return;
            }
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 0f);
            rt.pivot = new Vector2(0f, 0f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        private static UIButton CloneButton(UIEjectorWindow win, string name, Action<int> handler)
        {
            try
            {
                GameObject clone = UnityEngine.Object.Instantiate(win.applyPlanetBtn.gameObject, win.applyPlanetBtn.transform.parent);
                clone.name = name;
                UIButton btn = clone.GetComponent<UIButton>();
                if (btn == null)
                {
                    UnityEngine.Object.Destroy(clone);
                    return null;
                }
                btn.onClick += handler;
                btn.data = 0;
                // 克隆体可能继承了模板的禁用态（模板在弹射器窗口里常是灰的），这里强制可点。
                if (btn.button != null)
                {
                    btn.button.interactable = true;
                }
                btn.highlighted = false;
                Component localizer = clone.GetComponentInChildren<UnityEngine.UI.Text>(true) as Component;
                if (localizer != null)
                {
                    Component l2 = localizer.GetComponent("Localizer");
                    if (l2 != null)
                    {
                        UnityEngine.Object.Destroy(l2);
                    }
                }
                return btn;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[MassDriver] 克隆按钮失败（已隔离）：" + ex.Message);
                return null;
            }
        }

        private static void SetLabel(UIButton btn, string label)
        {
            try
            {
                UnityEngine.UI.Text text = btn.GetComponentInChildren<UnityEngine.UI.Text>(true);
                if (text != null && text.text != label)
                {
                    text.text = label;
                }
            }
            catch
            {
            }
        }

        // ------------------------------------------------------------------ 点击处理

        private static void OnPlanetClicked(int _)
        {
            DriverState st = CurrentState();
            Plugin.Log.LogInfo("[MassDriver] 点击「切换目标星球」st=" + (st != null));
            if (st == null)
            {
                return;
            }
            List<PlanetData> planets = SystemPlanets();
            if (planets.Count == 0)
            {
                return;
            }
            int index = -1;
            for (int i = 0; i < planets.Count; i++)
            {
                if (planets[i].id == st.TargetPlanetId)
                {
                    index = i;
                    break;
                }
            }
            // 0 → 第 1 颗……最后一颗 → 回到「自动」
            int next = index + 1;
            if (next >= planets.Count)
            {
                st.TargetPlanetId = 0;
                st.TargetStationId = 0;
            }
            else
            {
                st.TargetPlanetId = planets[next].id;
                st.TargetStationId = 0;
            }
        }

        private static void OnStationClicked(int _)
        {
            DriverState st = CurrentState();
            Plugin.Log.LogInfo("[MassDriver] 点击「切换目标物流塔」st=" + (st != null));
            if (st == null)
            {
                return;
            }
            List<StationComponent> stations = StationsOnPlanet(st.TargetPlanetId);
            if (stations.Count == 0)
            {
                st.TargetStationId = 0;
                return;
            }
            int index = -1;
            for (int i = 0; i < stations.Count; i++)
            {
                if (stations[i].id == st.TargetStationId)
                {
                    index = i;
                    break;
                }
            }
            int next = index + 1;
            st.TargetStationId = next >= stations.Count ? 0 : stations[next].id;
            if (st.TargetStationId > 0)
            {
                st.TargetPlanetId = stations[next].planetId;
            }
        }

        private static DriverState CurrentState()
        {
            if (_cache.window == null || _cache.entityId <= 0)
            {
                return null;
            }
            DriverState st;
            PlanetData planet = GameMain.localPlanet;
            if (planet == null || planet.factory == null)
            {
                return null;
            }
            return MassDriverCore.TryGetState(planet.factory, _cache.entityId, out st) ? st : null;
        }

        private static List<PlanetData> SystemPlanets()
        {
            List<PlanetData> list = new List<PlanetData>(8);
            StarData star = GameMain.localStar;
            if (star == null || star.planets == null)
            {
                return list;
            }
            for (int i = 0; i < star.planetCount && i < star.planets.Length; i++)
            {
                PlanetData p = star.planets[i];
                if (p != null)
                {
                    list.Add(p);
                }
            }
            return list;
        }

        private static List<StationComponent> StationsOnPlanet(int planetId)
        {
            List<StationComponent> list = new List<StationComponent>(8);
            if (planetId <= 0 || GameMain.data == null || GameMain.data.galacticTransport == null)
            {
                return list;
            }
            GalacticTransport gt = GameMain.data.galacticTransport;
            if (gt.stationPool == null)
            {
                return list;
            }
            for (int i = 1; i < gt.stationCursor; i++)
            {
                StationComponent s = gt.stationPool[i];
                if (s != null && s.id == i && s.isStellar && !s.isCollector && s.planetId == planetId)
                {
                    list.Add(s);
                }
            }
            return list;
        }

        private static string PlanetName(int planetId)
        {
            try
            {
                if (GameMain.data != null && GameMain.data.galaxy != null)
                {
                    PlanetData p = GameMain.data.galaxy.PlanetById(planetId);
                    if (p != null)
                    {
                        return p.displayName;
                    }
                }
            }
            catch
            {
            }
            return "星球#" + planetId;
        }
    }
}
