using System;
using System.Collections.Generic;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The bay's tools (SatsumaBay.Tools) when they're gone. MSC has one of each in its scene and no spawner for them, so
    // a copy of each is kept, switched off, from when it's first seen: a destroyed tool is remade from it (GarageMover).
    // A remade one lasts until MSC loads its save again, which brings its own one back (there's never two).
    public static class BayTools
    {
        const string Template = "PerkeleRim template: ";

        const float Retry = 5f;  // seconds before a copy that couldn't be taken is tried again

        static readonly Dictionary<string, GameObject> templates = new Dictionary<string, GameObject>();
        static float retryAt;

        // Takes the copies still missing (a scene load destroys them): from a tool neither in use (no copy has a part of
        // the car's hanging on it) nor in MSC's hand (the joint it drags it on).
        public static void KeepTemplates(Action<string> log)
        {
            if (Time.realtimeSinceStartup < retryAt) return;
            foreach (var tool in SatsumaBay.Tools)
            {
                GameObject template;
                if (templates.TryGetValue(tool.Name, out template) && template != null) continue;
                var go = GarageMover.FindTool(tool.Name);
                if (go == null || InUse(go.transform) || JackHandle.InHand(go))
                {
                    retryAt = Time.realtimeSinceStartup + Retry;
                    continue;
                }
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
            // The keeper holds a tool kinematic while its ground is missing: a copy taken then mustn't stay frozen.
            var body = made.GetComponent<Rigidbody>();
            if (body != null) body.isKinematic = false;
            return made;
        }

        // Not to be moved: the floor jack's lift up (it may hold the car), or something on the engine hoist's hook (MSC
        // hangs the block below the hook on a joint; bolted in the car too, the hoist would drag it along) or its hook's
        // bolts in.
        public static bool InUse(Transform tool)
        {
            var lift = tool.Find("Lifter/lift");
            if (lift != null && lift.localPosition.y > PerkeleRim.Protocol.Wire.ToolLiftMoved) return true;
            var hook = tool.Find("Hoist");
            if (hook == null) return false;
            foreach (Transform hung in hook)
                if (hung.GetComponent<Rigidbody>() != null) return true;
            foreach (var f in hook.GetComponents<PlayMakerFSM>())
            {
                if (f.FsmName != "Hook") continue;
                var bolted = f.FsmVariables.FindFsmBool("HoistBolted");
                return bolted != null && bolted.Value;
            }
            return false;
        }

        // The player's own one that FindTool doesn't see: in Kumpo's hand (inHand), switched off, or hung under something
        // else. Searched through the whole scene, so a tool is only called gone (and remade) when there is none: one in
        // use in the scene or under ITEMS (switched off too), not a switched-off prefab or pooled copy elsewhere. The
        // repair shop has a floor jack of its own, under REPAIRSHOP: not this one.
        public static GameObject Elsewhere(string name, Transform player, out bool inHand)
        {
            inHand = false;
            GameObject found = null;
            var items = GameObject.Find("ITEMS");
            foreach (GameObject go in Resources.FindObjectsOfTypeAll(typeof(GameObject)))
            {
                if (go.name != name || go.hideFlags != HideFlags.None) continue;
                var t = go.transform;
                if (player != null && t.IsChildOf(player)) { inHand = true; return go; }  // whatever the hand did to its body
                if (go.GetComponent<Rigidbody>() == null) continue;
                if (t.root.name == "REPAIRSHOP") continue;
                if (!go.activeInHierarchy && (items == null || !t.IsChildOf(items.transform))) continue;
                if (found == null || go.activeInHierarchy) found = go;
            }
            return found;
        }
    }
}
