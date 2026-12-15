using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace PerkeleRim.Game
{
    // New items from the store's own spawners (ShelfStocker.Spawn) set down in front of the player: the Workshop's
    // "Spawn car stuff" and the spike's "spawn". The spawner copies the condition of whatever lies at the shopping bag's
    // spot (an old bag: spoiled food), so a new item with a condition is held at 100 while it loads.
    public static class ItemSpawner
    {
        const float Ahead = 0.8f;     // meters in front of the player
        const float Apart = 0.25f;    // and between the items of one call
        const float Up = 0.3f;        // above the player's feet: they drop the last bit
        const float FreshFor = 3f;    // seconds a new item's Condition is held

        // count items of Spawner/CreateItems :: product; what it made (fewer, with a line in log, when the spawner
        // fails). owner runs the coroutine that keeps them fresh.
        public static List<GameObject> InFront(MonoBehaviour owner, Transform player, string product, int count, Action<string> log)
        {
            var made = new List<GameObject>();
            for (int i = 0; i < count; i++)
            {
                var item = ShelfStocker.Spawn(product, log);
                if (item == null) break;
                var at = player.position + player.forward * Ahead + player.right * (Apart * (i - (count - 1) / 2f)) + Vector3.up * Up;
                item.transform.position = at;
                var body = item.GetComponent<Rigidbody>();
                if (body != null)
                {
                    body.position = at;
                    body.velocity = Vector3.zero;
                }
                foreach (var f in item.GetComponents<PlayMakerFSM>())
                    if (f.FsmName == "Use" && f.FsmVariables.FindFsmFloat("Condition") != null) owner.StartCoroutine(KeepFresh(f, log));
                made.Add(item);
            }
            return made;
        }

        static IEnumerator KeepFresh(PlayMakerFSM use, Action<string> log)
        {
            for (float until = Time.realtimeSinceStartup + FreshFor; Time.realtimeSinceStartup < until && use != null; )
            {
                use.FsmVariables.FindFsmFloat("Condition").Value = 100f;
                yield return null;
            }
            if (use != null) log($"spawned {use.name}: condition {use.FsmVariables.FindFsmFloat("Condition").Value}, state {use.ActiveStateName}");
        }
    }
}
