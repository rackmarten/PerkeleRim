using System;
using System.Collections;
using System.Collections.Generic;
using PerkeleRim.Protocol;
using UnityEngine;

namespace PerkeleRim.Game
{
    // A vehicle's model for Skyrim, read from MSC's running vehicle (VanModel has the rules, for every
    // vehicle), and its pose every frame. Every MSC object of it with a mesh, switched off or not, is
    // one node straight under the model's root, its meshes in the node's frame (scale baked in);
    // VehicleParts then carries each node's pose relative to the vehicle and whether MSC draws it.
    // The player and items riding along are left out. Read in steps over several frames (ModelSender):
    // the nodes Fill poses change over to the new model only once it is read whole.
    public sealed unsafe class VehicleModel
    {
        Transform[] nodes = new Transform[0];  // ModelNode order
        Renderer[] renderers = new Renderer[0];
        Light[] lightObjects = new Light[0];  // ModelLight order
        string[] lightNames = new string[0];
        uint[] lightRoles = new uint[0];
        uint lastLights = uint.MaxValue;
        Action<string> lightLog;

        // ModelChunk.model of the model these nodes are of, 0 until it was asked for.
        public uint Id;

        // The van's rules for what isn't a light (glass blended, MSC's default material left out): also
        // the Satsuma's parts, each a model of its own (SatsumaParts), whose skinned meshes (the fan belt, the struts, the
        // halfshafts) are drawn too, baked as they are posed when read.
        public static readonly ModelSender.Look Plain = new ModelSender.Look { Key = "van", Keep = KeepMaterial, Adjust = Blend, Skinned = true };

        // Yields what it is doing after each bit of work, the model last. exclude (optional) leaves
        // objects out that are drawn otherwise: the Satsuma's attached parts, each a model of its own.
        public IEnumerable Read(string name, Transform car, Transform player, ModelSender sender, Action<string> log, Predicate<Transform> exclude = null)
        {
            if (car == null) yield break;  // gone since it was asked for
            var model = new ModelData { Name = name };
            var plain = Plain;
            var lit = new ModelSender.Look { Key = "lit", Keep = KeepMaterial, Diffuse = GlowTexture, Adjust = (m, data) => VanModel.Lit(Blend(m, data)) };
            var materials = new ModelSender.Materials();
            var found = new List<Transform>();
            var shown = new List<Renderer>();
            int switchedOff = 0, left = 0, lights = 0;
            foreach (var renderer in car.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer == null || car == null) continue;  // destroyed since
                var t = renderer.transform;
                var path = ModelSender.PathBelow(car, t);
                if ((player != null && t.IsChildOf(player)) || path.Contains("(itemx)") || VanModel.Skipped(path) || (exclude != null && exclude(t))) { left++; continue; }
                if (found.Count == Wire.VehiclePartCapacity)
                {
                    log($"vehicle model: more than {Wire.VehiclePartCapacity} objects, {path} left out");
                    left++;
                    continue;
                }
                var m = ModelSender.RelativeTo(car, t);
                var pose = Pose(car, t, m);
                var p = Position(pose);
                var q = Rotation(car, t);
                int before = model.Meshes.Count;
                bool light = VanModel.IsLight(path);
                foreach (var step in sender.AddRenderer(model, materials, renderer, pose.inverse * m, path.Replace('/', '|'), found.Count, light ? lit : plain))
                    yield return step;
                if (renderer == null || materials.Cut)  // it or its mesh destroyed while it was read
                {
                    model.Meshes.RemoveRange(before, model.Meshes.Count - before);
                    materials.Cut = false;
                    continue;
                }
                if (model.Meshes.Count == before) continue;
                model.Nodes.Add(new ModelNodeData { Name = path, Translation = new[] { p.x, p.y, p.z }, Rotation = new[] { q.x, q.y, q.z, q.w } });
                found.Add(t);
                shown.Add(renderer);
                if (!Visible(renderer)) switchedOff++;
                if (light) lights++;
            }
            if (car == null) yield break;  // the vehicle went meanwhile
            nodes = found.ToArray();
            renderers = shown.ToArray();
            ReadLights(car, model, log);
            log($"vehicle model: {name} has {nodes.Length} objects ({switchedOff} switched off, {lights} lights), {left} left out, " +
                $"{model.Meshes.Count} meshes, {lightObjects.Length} Unity lights");
            yield return model;
        }

        // MSC's own Unity Lights that Skyrim draws (VanModel.LightRole), with where they shine from
        // and along in the vehicle's frame; whether each is on goes out every frame in Fill.
        void ReadLights(Transform car, ModelData model, Action<string> log)
        {
            var found = new List<Light>();
            foreach (var light in car.GetComponentsInChildren<Light>(true))
            {
                var role = VanModel.LightRole(ModelSender.PathBelow(car, light.transform), light.type == LightType.Spot);
                if (role == 0) continue;
                if (found.Count == Wire.ModelLightMax) break;
                var p = Position(Matrix4x4.TRS(ModelSender.RelativeTo(car, light.transform).GetColumn(3), Quaternion.identity, Vector3.one));
                var d = Quaternion.Inverse(car.rotation) * light.transform.forward;
                model.Lights.Add(new ModelLightData
                {
                    Role = role,
                    Color = new[] { light.color.r, light.color.g, light.color.b },
                    Position = new[] { p.x, p.y, p.z },
                    Direction = new[] { d.x, d.z, d.y },  // Unity to Skyrim axes
                });
                found.Add(light);
            }
            lightObjects = found.ToArray();
            lightRoles = new uint[found.Count];
            for (int i = 0; i < found.Count; i++) lightRoles[i] = model.Lights[i].Role;
            lightLog = log;
            lightNames = new string[found.Count];
            for (int i = 0; i < found.Count; i++) lightNames[i] = ModelSender.PathBelow(car, found[i].transform);
        }

        // Every node's pose as MSC has it right now, and whether MSC draws it.
        public void Fill(Transform car, ref VehicleParts s)
        {
            s.model = Id;
            s.count = (uint)nodes.Length;
            uint on = 0;
            for (int i = 0; i < lightObjects.Length; i++)
                if (lightObjects[i] != null && lightObjects[i].enabled && lightObjects[i].gameObject.activeInHierarchy) on |= 1u << i;
            s.lights = on;
            float low = 0f, high = 0f;
            int lowOn = 0, highOn = 0;
            for (int i = 0; i < lightObjects.Length; i++)
            {
                if ((on >> i & 1) == 0) continue;
                if (lightRoles[i] == Wire.LightLow) { low += lightObjects[i].intensity / VanModel.LowBeamIntensity; lowOn++; }
                if (lightRoles[i] == Wire.LightHigh) { high += lightObjects[i].intensity / VanModel.HighBeamIntensity; highOn++; }
            }
            s.lowLevel = lowOn > 0 ? low / lowOn : 0f;
            s.highLevel = highOn > 0 ? high / highOn : 0f;
            if (on != lastLights && lightLog != null)
            {
                lastLights = on;
                for (int i = 0; i < lightObjects.Length; i++)
                {
                    var l = lightObjects[i];
                    if (l == null) continue;
                    lightLog($"vehicle lights {Id:X8}: {lightNames[i]} on {(on >> i & 1)} enabled {l.enabled} self {l.gameObject.activeSelf} hier {l.gameObject.activeInHierarchy} intensity {l.intensity}");
                }
            }
            for (int i = 0; i < nodes.Length; i++)
            {
                var t = nodes[i];
                if (t == null) continue;  // destroyed: stays hidden
                var p = Position(Pose(car, t, ModelSender.RelativeTo(car, t)));
                var q = Rotation(car, t);
                var part = new VehiclePart { flags = Visible(renderers[i]) ? Wire.PartVisible : 0u };
                part.translation[0] = p.x;
                part.translation[1] = p.y;
                part.translation[2] = p.z;
                part.rotation[0] = q.x;
                part.rotation[1] = q.y;
                part.rotation[2] = q.z;
                part.rotation[3] = q.w;
                s.Set(i, part);
            }
        }

        static bool Visible(Renderer r) => r != null && r.enabled && r.gameObject.activeInHierarchy;

        // t's frame in the vehicle's (Unity space, no scale): its pivot from the local transforms
        // (RelativeTo, precise far from Unity's origin), its rotation relative to the vehicle's.
        static Matrix4x4 Pose(Transform car, Transform t, Matrix4x4 relative) =>
            Matrix4x4.TRS(relative.GetColumn(3), Quaternion.Inverse(car.rotation) * t.rotation, Vector3.one);

        static Vec3 Position(Matrix4x4 pose)
        {
            var c = pose.GetColumn(3);
            return Coords.UnityToSkyrim(new Vec3(c.x, c.y, c.z));
        }

        static Quat Rotation(Transform car, Transform t)
        {
            var r = Quaternion.Inverse(car.rotation) * t.rotation;
            return Coords.UnityToSkyrim(new Quat(r.x, r.y, r.z, r.w));
        }

        static bool KeepMaterial(Material m) => m != null && !VanModel.SkipMaterial(m.name) && !VanModel.SkipShader(m.shader != null ? m.shader.name : null);

        static ModelMaterialData Blend(Material m, ModelMaterialData data)
        {
            if (VanModel.BlendMaterial(m.name)) data.Flags = (data.Flags & ~Wire.MaterialCutout) | Wire.MaterialBlend;
            return data;
        }

        // What a light glows with: its "_lit" texture when it has one, else its diffuse (the light
        // textures are drawn switched on).
        static Texture GlowTexture(Material m)
        {
            foreach (var name in new[] { "_EmissionMap", "_Illum", "_DetailAlbedoMap" })
            {
                var t = m.HasProperty(name) ? m.GetTexture(name) : null;
                if (t != null && t.name.Contains("_lit")) return t;
            }
            return m.mainTexture;
        }
    }
}
