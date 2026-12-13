using System;
using System.Collections.Generic;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The bay's tools (SatsumaBay.Tools) when they're gone. MSC has one of each in its scene and no spawner for them, so
    // a copy of each is kept, switched off, from when it's first seen: a destroyed tool is remade from it (GarageMover).
    // A remade one isn't in MSC's save: after MSC starts again its own is back.
    public static class BayTools
    {
        const string Template = "PerkeleRim template: ";

        static readonly Dictionary<string, GameObject> templates = new Dictionary<string, GameObject>();

        // Takes the copies still missing (a scene load destroys them): from a tool lying loose, a jack with its lift down.
        public static void KeepTemplates(Action<string> log)
        {
            foreach (var tool in SatsumaBay.Tools)
            {
                GameObject template;
                if (templates.TryGetValue(tool.Name, out template) && template != null) continue;
                var go = GarageMover.FindTool(tool.Name);
                if (go == null || Raised(go.transform)) continue;
                // A copy of an active object wakes where its original stands; switched off in the same frame, its FSMs
                // never start and no physics step sees it.
                var copy = (GameObject)UnityEngine.Object.Instantiate(go);
                copy.SetActive(false);
                copy.name = Template + tool.Name;
                templates[tool.Name] = copy;
                log($"garage: a spare of the {tool.Name} kept, in case it goes");
            }
        }

        // A new one, under MSC's ITEMS as its own is; null when no copy was taken. Placing it is the caller's.
        public static GameObject Make(string name, Vector3 at, Action<string> log)
        {
            GameObject template;
            var items = GameObject.Find("ITEMS");
            if (items == null || !templates.TryGetValue(name, out template) || template == null)
            {
                log($"garage: no new {name}: {(items == null ? "no ITEMS" : "no spare was taken")}");
                return null;
            }
            var made = (GameObject)UnityEngine.Object.Instantiate(template);
            made.name = name;
            made.transform.parent = items.transform;
            made.transform.position = at;
            made.SetActive(true);
            return made;
        }

        // Its lift up (the floor jack).
        public static bool Raised(Transform tool)
        {
            var lift = tool.Find("Lifter/lift");
            return lift != null && lift.localPosition.y > PerkeleRim.Protocol.Wire.ToolLiftMoved;
        }

        // The player's own one that FindTool doesn't see: in Kumpo's hand (inHand), or switched off under ITEMS or at the
        // root. Null when there is none (destroyed). The repair shop has a floor jack of its own, under REPAIRSHOP.
        public static GameObject Elsewhere(string name, Transform player, out bool inHand)
        {
            inHand = false;
            foreach (GameObject go in Resources.FindObjectsOfTypeAll(typeof(GameObject)))
            {
                if (go.name != name || go.hideFlags != HideFlags.None) continue;
                var t = go.transform;
                if (player != null && t.IsChildOf(player)) { inHand = true; return go; }
                if (t.parent == null || (t.parent.name == "ITEMS" && t.parent.parent == null)) return go;
            }
            return null;
        }
    }
}
