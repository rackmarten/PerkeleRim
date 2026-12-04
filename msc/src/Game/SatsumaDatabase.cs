using System.Collections.Generic;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The objects MSC's part database names as the Satsuma's parts: each entry's Data FSM under Database/DatabaseBody,
    // DatabaseMotor and DatabaseMechanics has ThisPart (the part's object), and SpawnThis for a part MSC swaps objects
    // for (the loose radiator; docs/FSM_MAP.md, "Building the Satsuma"). Knows a loose part wherever it lies: a save's
    // load puts it under CARPARTS, MSC's Remove part and its hand's drop leave it at the scene's root.
    public static class SatsumaDatabase
    {
        static readonly string[] Sections = { "DatabaseBody", "DatabaseMotor", "DatabaseMechanics" };
        const float ReadEvery = 5f;  // seconds between reading the entries again (a part bought later is a new object)
        static readonly HashSet<GameObject> parts = new HashSet<GameObject>();
        static GameObject database;  // MSC's Database root, found once a scene
        static float nextRead;
        static int looks;            // looks for it so far, for the full scan's backoff

        // Whether MSC's database has this object as one of the Satsuma's parts.
        public static bool Has(GameObject go)
        {
            if (go == null) return false;
            if (Time.realtimeSinceStartup >= nextRead) Read();
            return parts.Contains(go);
        }

        static void Read()
        {
            nextRead = Time.realtimeSinceStartup + ReadEvery;
            parts.Clear();
            if (database == null)
            {
                // As PartLink finds it: through a section (another object is named Database too), the full scan of MSC's
                // objects only every sixth look.
                var body = GameObject.Find("Database/DatabaseBody");
                database = body != null && body.transform.parent != null ? body.transform.parent.gameObject
                         : (looks++ % 6 == 0 ? PartLink.RootWith("Database", "DatabaseBody") : null);
            }
            if (database == null) return;
            foreach (var section in Sections)
            {
                var root = database.transform.Find(section);
                if (root == null) continue;
                for (int i = 0; i < root.childCount; i++)
                    foreach (var fsm in root.GetChild(i).GetComponents<PlayMakerFSM>())
                    {
                        if (fsm.FsmName != "Data") continue;
                        Add(fsm.FsmVariables.FindFsmGameObject("ThisPart"));
                        Add(fsm.FsmVariables.FindFsmGameObject("SpawnThis"));
                        break;
                    }
            }
        }

        static void Add(HutongGames.PlayMaker.FsmGameObject v)
        {
            if (v != null && v.Value != null) parts.Add(v.Value);
        }
    }
}
