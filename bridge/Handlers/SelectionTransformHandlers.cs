using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using PEPlugin.Pmd;
using PEPlugin.Pmx;
using PEPlugin.SDX;
using PmxAgentBridge.Core;
using PmxAgentBridge.Server;

namespace PmxAgentBridge.Handlers
{
    public sealed class SelectionTransformHandlers : IOperationHandler
    {
        public string[] Domains => new[] { "selection", "transform" };

        public object Handle(string domain, string action, BridgeContext ctx, JsonArgs args)
        {
            switch (domain)
            {
                case "selection": return HandleSelection(action, ctx, args);
                case "transform": return HandleTransform(action, ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_DOMAIN", "Unsupported domain '" + domain + "'.");
            }
        }

        // =====================================================================
        // selection.*
        // =====================================================================

        private object HandleSelection(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "get":
                {
                    string entity = (args.GetString("entity", "all") ?? "all").Trim().ToLowerInvariant();
                    return ctx.RunOnUi(() =>
                    {
                        if (entity == "all")
                        {
                            var verts = GetSelectedIndices(ctx, "vertex");
                            var faces = GetSelectedIndices(ctx, "face");
                            var mats = GetSelectedIndices(ctx, "material");
                            var bones = GetSelectedIndices(ctx, "bone");
                            var morphs = GetSelectedIndices(ctx, "morph");
                            var bodies = GetSelectedIndices(ctx, "body");
                            var joints = GetSelectedIndices(ctx, "joint");

                            int cap = Math.Min(ctx.Fold.Limit, 200);
                            return new Dictionary<string, object>
                            {
                                ["counts"] = new Dictionary<string, object>
                                {
                                    ["vertex"] = verts.Length,
                                    ["face"] = faces.Length,
                                    ["material"] = mats.Length,
                                    ["bone"] = bones.Length,
                                    ["morph"] = morphs.Length,
                                    ["body"] = bodies.Length,
                                    ["joint"] = joints.Length
                                },
                                ["vertex"] = SliceInts(verts, 0, cap),
                                ["face"] = SliceInts(faces, 0, cap),
                                ["material"] = SliceInts(mats, 0, cap),
                                ["bone"] = SliceInts(bones, 0, cap),
                                ["morph"] = SliceInts(morphs, 0, cap),
                                ["body"] = SliceInts(bodies, 0, cap),
                                ["joint"] = SliceInts(joints, 0, cap)
                            };
                        }

                        var all = GetSelectedIndices(ctx, entity);
                        var slice = ResponseShaper.Slice(all, ctx.Fold, out int total, out int offset, out int limit, out bool hasMore, out int? nextOffset);
                        return new Dictionary<string, object>
                        {
                            ["entity"] = entity,
                            ["total"] = total,
                            ["offset"] = offset,
                            ["limit"] = limit,
                            ["hasMore"] = hasMore,
                            ["nextOffset"] = nextOffset,
                            ["indices"] = slice
                        };
                    });
                }

                case "set":
                {
                    string entity = args.RequireString("entity").Trim().ToLowerInvariant();
                    int[] indices = args.GetIntArray("indices") ?? new int[0];
                    string mode = (args.GetString("mode", "replace") ?? "replace").Trim().ToLowerInvariant();

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var map = PmxIndexMap.Build(pmx);
                        int maxCount = GetEntityCount(pmx, map, entity);
                        int[] updated = ApplySelectionMode(GetSelectedIndices(ctx, entity), indices, mode, maxCount);
                        SetSelectedIndices(ctx, entity, updated);
                        ctx.Connector.View.PmxView.UpdateView();

                        return new Dictionary<string, object>
                        {
                            ["entity"] = entity,
                            ["mode"] = mode,
                            ["count"] = updated.Length
                        };
                    });
                }

                case "clear":
                {
                    string entity = (args.GetString("entity", "all") ?? "all").Trim().ToLowerInvariant();
                    return ctx.RunOnUi(() =>
                    {
                        if (entity == "all")
                        {
                            string[] allEntities = { "vertex", "face", "material", "bone", "morph", "body", "joint" };
                            for (int i = 0; i < allEntities.Length; i++)
                                SetSelectedIndices(ctx, allEntities[i], new int[0]);
                        }
                        else
                        {
                            SetSelectedIndices(ctx, entity, new int[0]);
                        }
                        ctx.Connector.View.PmxView.UpdateView();
                        return new Dictionary<string, object>
                        {
                            ["cleared"] = entity
                        };
                    });
                }

                case "invert":
                {
                    string entity = args.RequireString("entity").Trim().ToLowerInvariant();
                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var map = PmxIndexMap.Build(pmx);
                        int maxCount = GetEntityCount(pmx, map, entity);
                        var current = new HashSet<int>(GetSelectedIndices(ctx, entity));
                        var inverted = new List<int>(Math.Max(0, maxCount - current.Count));
                        for (int i = 0; i < maxCount; i++)
                        {
                            if (!current.Contains(i))
                                inverted.Add(i);
                        }
                        var arr = inverted.ToArray();
                        SetSelectedIndices(ctx, entity, arr);
                        ctx.Connector.View.PmxView.UpdateView();

                        return new Dictionary<string, object>
                        {
                            ["entity"] = entity,
                            ["count"] = arr.Length
                        };
                    });
                }

                case "by_material":
                {
                    object matKey = args.GetRaw("material");
                    if (matKey == null)
                        throw new BridgeException("INVALID_PARAMS", "Missing required parameter 'material'.");
                    string mode = (args.GetString("mode", "replace") ?? "replace").Trim().ToLowerInvariant();

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var map = PmxIndexMap.Build(pmx);
                        int matIdx = map.ResolveMaterial(matKey, true);
                        var mat = pmx.Material[matIdx];

                        var vSet = new HashSet<int>();
                        var fList = new List<int>(mat.Faces.Count);
                        int faceStart = map.MaterialFaceStart[matIdx];
                        for (int fi = 0; fi < mat.Faces.Count; fi++)
                        {
                            fList.Add(faceStart + fi);
                            var f = mat.Faces[fi];
                            int i1 = map.IndexOf(f.Vertex1); if (i1 >= 0) vSet.Add(i1);
                            int i2 = map.IndexOf(f.Vertex2); if (i2 >= 0) vSet.Add(i2);
                            int i3 = map.IndexOf(f.Vertex3); if (i3 >= 0) vSet.Add(i3);
                        }

                        var vArr = new int[vSet.Count];
                        vSet.CopyTo(vArr);
                        Array.Sort(vArr);

                        int[] newVerts = ApplySelectionMode(GetSelectedIndices(ctx, "vertex"), vArr, mode, pmx.Vertex.Count);
                        int[] newFaces = ApplySelectionMode(GetSelectedIndices(ctx, "face"), fList.ToArray(), mode, map.TotalFaceCount);
                        int[] newMats = ApplySelectionMode(GetSelectedIndices(ctx, "material"), new[] { matIdx }, mode, pmx.Material.Count);

                        SetSelectedIndices(ctx, "vertex", newVerts);
                        SetSelectedIndices(ctx, "face", newFaces);
                        SetSelectedIndices(ctx, "material", newMats);
                        ctx.Connector.View.PmxView.UpdateView();

                        return new Dictionary<string, object>
                        {
                            ["materialIndex"] = matIdx,
                            ["materialName"] = mat.Name ?? "",
                            ["selectedVertices"] = newVerts.Length,
                            ["selectedFaces"] = newFaces.Length
                        };
                    });
                }

                case "by_bone":
                {
                    object boneKey = args.GetRaw("bone");
                    if (boneKey == null)
                        throw new BridgeException("INVALID_PARAMS", "Missing required parameter 'bone'.");
                    float minWeight = args.GetFloat("minWeight", 0.001f);
                    string mode = (args.GetString("mode", "replace") ?? "replace").Trim().ToLowerInvariant();

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var map = PmxIndexMap.Build(pmx);
                        int boneIdx = map.ResolveBone(boneKey, true);
                        var bone = pmx.Bone[boneIdx];

                        var matched = new List<int>();
                        for (int i = 0; i < pmx.Vertex.Count; i++)
                        {
                            var v = pmx.Vertex[i];
                            float w = GetVertexBoneWeight(v, bone);
                            if (w >= minWeight)
                                matched.Add(i);
                        }

                        int[] newVerts = ApplySelectionMode(GetSelectedIndices(ctx, "vertex"), matched.ToArray(), mode, pmx.Vertex.Count);
                        SetSelectedIndices(ctx, "vertex", newVerts);
                        ctx.Connector.View.PmxView.UpdateView();

                        return new Dictionary<string, object>
                        {
                            ["boneIndex"] = boneIdx,
                            ["boneName"] = bone.Name ?? "",
                            ["minWeight"] = minWeight,
                            ["matchedVertices"] = matched.Count,
                            ["selectedVertices"] = newVerts.Length
                        };
                    });
                }

                case "by_morph":
                {
                    object morphKey = args.GetRaw("morph");
                    if (morphKey == null)
                        throw new BridgeException("INVALID_PARAMS", "Missing required parameter 'morph'.");
                    string mode = (args.GetString("mode", "replace") ?? "replace").Trim().ToLowerInvariant();

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var map = PmxIndexMap.Build(pmx);
                        int morphIdx = map.ResolveMorph(morphKey, true);
                        var morph = pmx.Morph[morphIdx];

                        var vSet = new HashSet<int>();
                        var bSet = new HashSet<int>();
                        var mSet = new HashSet<int>();
                        var rbSet = new HashSet<int>();

                        CollectMorphTargets(morph, map, vSet, bSet, mSet, rbSet, new HashSet<IPXMorph>());

                        string affectedEntity = "vertex";
                        int count = 0;
                        if (vSet.Count > 0)
                        {
                            var arr = ToSortedArray(vSet);
                            int[] next = ApplySelectionMode(GetSelectedIndices(ctx, "vertex"), arr, mode, pmx.Vertex.Count);
                            SetSelectedIndices(ctx, "vertex", next);
                            affectedEntity = "vertex";
                            count = next.Length;
                        }
                        if (bSet.Count > 0)
                        {
                            var arr = ToSortedArray(bSet);
                            int[] next = ApplySelectionMode(GetSelectedIndices(ctx, "bone"), arr, mode, pmx.Bone.Count);
                            SetSelectedIndices(ctx, "bone", next);
                            affectedEntity = "bone";
                            count = next.Length;
                        }
                        if (mSet.Count > 0)
                        {
                            var arr = ToSortedArray(mSet);
                            int[] next = ApplySelectionMode(GetSelectedIndices(ctx, "material"), arr, mode, pmx.Material.Count);
                            SetSelectedIndices(ctx, "material", next);
                            affectedEntity = "material";
                            count = next.Length;
                        }
                        if (rbSet.Count > 0)
                        {
                            var arr = ToSortedArray(rbSet);
                            int[] next = ApplySelectionMode(GetSelectedIndices(ctx, "body"), arr, mode, pmx.Body.Count);
                            SetSelectedIndices(ctx, "body", next);
                            affectedEntity = "body";
                            count = next.Length;
                        }

                        ctx.Connector.View.PmxView.UpdateView();
                        return new Dictionary<string, object>
                        {
                            ["morphIndex"] = morphIdx,
                            ["morphName"] = morph.Name ?? "",
                            ["morphKind"] = morph.Kind.ToString(),
                            ["entity"] = affectedEntity,
                            ["count"] = count
                        };
                    });
                }

                case "by_aabb":
                {
                    string entity = (args.GetString("entity", "vertex") ?? "vertex").Trim().ToLowerInvariant();
                    V3 min = args.GetV3("min");
                    V3 max = args.GetV3("max");
                    if (min == null || max == null)
                        throw new BridgeException("INVALID_PARAMS", "Missing required vec3 parameters 'min' and 'max'.");

                    float minX = Math.Min(min.X, max.X), maxX = Math.Max(min.X, max.X);
                    float minY = Math.Min(min.Y, max.Y), maxY = Math.Max(min.Y, max.Y);
                    float minZ = Math.Min(min.Z, max.Z), maxZ = Math.Max(min.Z, max.Z);
                    string mode = (args.GetString("mode", "replace") ?? "replace").Trim().ToLowerInvariant();

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var map = PmxIndexMap.Build(pmx);
                        var matched = new List<int>();

                        Func<V3, bool> inside = p => p != null &&
                            p.X >= minX && p.X <= maxX &&
                            p.Y >= minY && p.Y <= maxY &&
                            p.Z >= minZ && p.Z <= maxZ;

                        switch (entity)
                        {
                            case "vertex":
                                for (int i = 0; i < pmx.Vertex.Count; i++)
                                    if (inside(pmx.Vertex[i].Position)) matched.Add(i);
                                break;
                            case "bone":
                                for (int i = 0; i < pmx.Bone.Count; i++)
                                    if (inside(pmx.Bone[i].Position)) matched.Add(i);
                                break;
                            case "body":
                                for (int i = 0; i < pmx.Body.Count; i++)
                                    if (inside(pmx.Body[i].Position)) matched.Add(i);
                                break;
                            case "joint":
                                for (int i = 0; i < pmx.Joint.Count; i++)
                                    if (inside(pmx.Joint[i].Position)) matched.Add(i);
                                break;
                            default:
                                throw new BridgeException("INVALID_PARAMS", "by_aabb supports vertex, bone, body, or joint.");
                        }

                        int maxCount = GetEntityCount(pmx, map, entity);
                        int[] next = ApplySelectionMode(GetSelectedIndices(ctx, entity), matched.ToArray(), mode, maxCount);
                        SetSelectedIndices(ctx, entity, next);
                        ctx.Connector.View.PmxView.UpdateView();

                        return new Dictionary<string, object>
                        {
                            ["entity"] = entity,
                            ["matched"] = matched.Count,
                            ["selected"] = next.Length
                        };
                    });
                }

                case "by_name":
                {
                    string entity = args.RequireString("entity").Trim().ToLowerInvariant();
                    string pattern = args.RequireString("pattern");
                    bool isRegex = args.GetBool("regex", false);
                    string mode = (args.GetString("mode", "replace") ?? "replace").Trim().ToLowerInvariant();

                    Regex rx = null;
                    if (isRegex)
                    {
                        try { rx = new Regex(pattern, RegexOptions.IgnoreCase); }
                        catch (Exception ex) { throw new BridgeException("INVALID_PARAMS", "Invalid regex: " + ex.Message); }
                    }

                    Func<string, string, bool> matchFn = (n1, n2) =>
                    {
                        if (rx != null)
                            return (!string.IsNullOrEmpty(n1) && rx.IsMatch(n1)) || (!string.IsNullOrEmpty(n2) && rx.IsMatch(n2));
                        return (!string.IsNullOrEmpty(n1) && n1.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0) ||
                               (!string.IsNullOrEmpty(n2) && n2.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0);
                    };

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var map = PmxIndexMap.Build(pmx);
                        var matched = new List<int>();

                        switch (entity)
                        {
                            case "material":
                                for (int i = 0; i < pmx.Material.Count; i++)
                                    if (matchFn(pmx.Material[i].Name, pmx.Material[i].NameE)) matched.Add(i);
                                break;
                            case "bone":
                                for (int i = 0; i < pmx.Bone.Count; i++)
                                    if (matchFn(pmx.Bone[i].Name, pmx.Bone[i].NameE)) matched.Add(i);
                                break;
                            case "morph":
                                for (int i = 0; i < pmx.Morph.Count; i++)
                                    if (matchFn(pmx.Morph[i].Name, pmx.Morph[i].NameE)) matched.Add(i);
                                break;
                            case "body":
                                for (int i = 0; i < pmx.Body.Count; i++)
                                    if (matchFn(pmx.Body[i].Name, pmx.Body[i].NameE)) matched.Add(i);
                                break;
                            case "joint":
                                for (int i = 0; i < pmx.Joint.Count; i++)
                                    if (matchFn(pmx.Joint[i].Name, pmx.Joint[i].NameE)) matched.Add(i);
                                break;
                            default:
                                throw new BridgeException("INVALID_PARAMS", "by_name supports material, bone, morph, body, or joint.");
                        }

                        int maxCount = GetEntityCount(pmx, map, entity);
                        int[] next = ApplySelectionMode(GetSelectedIndices(ctx, entity), matched.ToArray(), mode, maxCount);
                        SetSelectedIndices(ctx, entity, next);
                        ctx.Connector.View.PmxView.UpdateView();

                        return new Dictionary<string, object>
                        {
                            ["entity"] = entity,
                            ["pattern"] = pattern,
                            ["matched"] = matched.Count,
                            ["selected"] = next.Length
                        };
                    });
                }

                case "mask_vertices":
                {
                    string maskAction = (args.GetString("action", "unhide_all") ?? "unhide_all").Trim().ToLowerInvariant();
                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var view = ctx.Connector.View.PmxView;
                        int total = pmx.Vertex.Count;

                        if (maskAction == "get")
                        {
                            var vis = view.GetVertexIndices() ?? new int[0];
                            return new Dictionary<string, object>
                            {
                                ["totalVertices"] = total,
                                ["visibleCount"] = vis.Length,
                                ["hiddenCount"] = Math.Max(0, total - vis.Length)
                            };
                        }

                        int[] newVisible;
                        if (maskAction == "unhide_all")
                        {
                            newVisible = new int[total];
                            for (int i = 0; i < total; i++) newVisible[i] = i;
                        }
                        else if (maskAction == "hide_selected")
                        {
                            var curVis = view.GetVertexIndices();
                            var visSet = new HashSet<int>();
                            if (curVis != null && curVis.Length > 0)
                            {
                                for (int i = 0; i < curVis.Length; i++) visSet.Add(curVis[i]);
                            }
                            else
                            {
                                for (int i = 0; i < total; i++) visSet.Add(i);
                            }
                            var sel = view.GetSelectedVertexIndices() ?? new int[0];
                            for (int i = 0; i < sel.Length; i++) visSet.Remove(sel[i]);
                            newVisible = ToSortedArray(visSet);
                        }
                        else if (maskAction == "hide_unselected")
                        {
                            newVisible = view.GetSelectedVertexIndices() ?? new int[0];
                        }
                        else
                        {
                            throw new BridgeException("INVALID_PARAMS", "Unknown mask action '" + maskAction + "'.");
                        }

                        view.SetVertexIndices(newVisible);
                        view.UpdateView();

                        return new Dictionary<string, object>
                        {
                            ["action"] = maskAction,
                            ["totalVertices"] = total,
                            ["visibleCount"] = newVisible.Length,
                            ["hiddenCount"] = Math.Max(0, total - newVisible.Length)
                        };
                    });
                }

                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'selection." + action + "'.");
            }
        }

        // =====================================================================
        // transform.*
        // =====================================================================

        private object HandleTransform(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "move":
                {
                    V3 delta = args.GetV3("delta");
                    if (delta == null)
                        throw new BridgeException("INVALID_PARAMS", "Missing required vec3 parameter 'delta'.");
                    string[] entities = args.GetStringArray("entities") ?? new[] { "vertex" };
                    int[] explicitIndices = args.GetIntArray("indices");

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var moved = new Dictionary<string, object>();
                        int totalMoved = 0;

                        foreach (var rawEnt in entities)
                        {
                            string ent = (rawEnt ?? "").Trim().ToLowerInvariant();
                            int[] idxs = explicitIndices ?? GetSelectedIndices(ctx, ent);
                            int cnt = 0;

                            if (ent == "vertex")
                            {
                                for (int i = 0; i < idxs.Length; i++)
                                {
                                    int idx = idxs[i];
                                    if (idx < 0 || idx >= pmx.Vertex.Count) continue;
                                    var v = pmx.Vertex[idx];
                                    v.Position = AddV3(v.Position, delta);
                                    if (v.SDEF)
                                    {
                                        v.SDEF_C = AddV3(v.SDEF_C, delta);
                                        v.SDEF_R0 = AddV3(v.SDEF_R0, delta);
                                        v.SDEF_R1 = AddV3(v.SDEF_R1, delta);
                                    }
                                    cnt++;
                                }
                            }
                            else if (ent == "bone")
                            {
                                for (int i = 0; i < idxs.Length; i++)
                                {
                                    int idx = idxs[i];
                                    if (idx < 0 || idx >= pmx.Bone.Count) continue;
                                    pmx.Bone[idx].Position = AddV3(pmx.Bone[idx].Position, delta);
                                    cnt++;
                                }
                            }
                            else if (ent == "body")
                            {
                                for (int i = 0; i < idxs.Length; i++)
                                {
                                    int idx = idxs[i];
                                    if (idx < 0 || idx >= pmx.Body.Count) continue;
                                    pmx.Body[idx].Position = AddV3(pmx.Body[idx].Position, delta);
                                    cnt++;
                                }
                            }
                            else if (ent == "joint")
                            {
                                for (int i = 0; i < idxs.Length; i++)
                                {
                                    int idx = idxs[i];
                                    if (idx < 0 || idx >= pmx.Joint.Count) continue;
                                    pmx.Joint[idx].Position = AddV3(pmx.Joint[idx].Position, delta);
                                    cnt++;
                                }
                            }

                            moved[ent] = cnt;
                            totalMoved += cnt;
                        }

                        if (totalMoved > 0)
                            CommitEntities(ctx, pmx, entities);

                        return new Dictionary<string, object>
                        {
                            ["moved"] = moved,
                            ["totalMoved"] = totalMoved,
                            ["delta"] = JsonCodec.V3ToArray(delta)
                        };
                    });
                }

                case "rotate":
                {
                    V3 eulerDeg = args.GetV3("eulerDeg");
                    if (eulerDeg == null)
                        throw new BridgeException("INVALID_PARAMS", "Missing required vec3 parameter 'eulerDeg'.");
                    V3 pivotArg = args.GetV3("pivot");
                    string[] entities = args.GetStringArray("entities") ?? new[] { "vertex" };
                    int[] explicitIndices = args.GetIntArray("indices");
                    bool rotateNormals = args.GetBool("rotateNormals", true);

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        V3 pivot = pivotArg ?? ComputeTargetCentroid(ctx, pmx, entities, explicitIndices);
                        float[,] rot = BuildEulerMatrixDeg(eulerDeg.X, eulerDeg.Y, eulerDeg.Z);

                        var rotated = new Dictionary<string, object>();
                        int total = 0;
                        foreach (var rawEnt in entities)
                        {
                            string ent = (rawEnt ?? "").Trim().ToLowerInvariant();
                            int[] idxs = explicitIndices ?? GetSelectedIndices(ctx, ent);
                            int cnt = 0;

                            if (ent == "vertex")
                            {
                                for (int i = 0; i < idxs.Length; i++)
                                {
                                    int idx = idxs[i];
                                    if (idx < 0 || idx >= pmx.Vertex.Count) continue;
                                    var v = pmx.Vertex[idx];
                                    v.Position = RotateAround(v.Position, pivot, rot);
                                    if (rotateNormals && v.Normal != null)
                                    {
                                        var n = MulMat3(rot, v.Normal);
                                        n.Normalize();
                                        v.Normal = n;
                                    }
                                    if (v.SDEF)
                                    {
                                        v.SDEF_C = RotateAround(v.SDEF_C, pivot, rot);
                                        v.SDEF_R0 = RotateAround(v.SDEF_R0, pivot, rot);
                                        v.SDEF_R1 = RotateAround(v.SDEF_R1, pivot, rot);
                                    }
                                    cnt++;
                                }
                            }
                            else if (ent == "bone")
                            {
                                for (int i = 0; i < idxs.Length; i++)
                                {
                                    int idx = idxs[i];
                                    if (idx < 0 || idx >= pmx.Bone.Count) continue;
                                    var b = pmx.Bone[idx];
                                    b.Position = RotateAround(b.Position, pivot, rot);
                                    if (b.ToBone == null && b.ToOffset != null)
                                        b.ToOffset = MulMat3(rot, b.ToOffset);
                                    cnt++;
                                }
                            }
                            else if (ent == "body")
                            {
                                for (int i = 0; i < idxs.Length; i++)
                                {
                                    int idx = idxs[i];
                                    if (idx < 0 || idx >= pmx.Body.Count) continue;
                                    var rb = pmx.Body[idx];
                                    rb.Position = RotateAround(rb.Position, pivot, rot);
                                    if (rb.Rotation != null)
                                    {
                                        rb.Rotation = new V3(
                                            rb.Rotation.X + DegToRad(eulerDeg.X),
                                            rb.Rotation.Y + DegToRad(eulerDeg.Y),
                                            rb.Rotation.Z + DegToRad(eulerDeg.Z));
                                    }
                                    cnt++;
                                }
                            }
                            else if (ent == "joint")
                            {
                                for (int i = 0; i < idxs.Length; i++)
                                {
                                    int idx = idxs[i];
                                    if (idx < 0 || idx >= pmx.Joint.Count) continue;
                                    var j = pmx.Joint[idx];
                                    j.Position = RotateAround(j.Position, pivot, rot);
                                    if (j.Rotation != null)
                                    {
                                        j.Rotation = new V3(
                                            j.Rotation.X + DegToRad(eulerDeg.X),
                                            j.Rotation.Y + DegToRad(eulerDeg.Y),
                                            j.Rotation.Z + DegToRad(eulerDeg.Z));
                                    }
                                    cnt++;
                                }
                            }

                            rotated[ent] = cnt;
                            total += cnt;
                        }

                        if (total > 0)
                            CommitEntities(ctx, pmx, entities);

                        return new Dictionary<string, object>
                        {
                            ["rotated"] = rotated,
                            ["totalRotated"] = total,
                            ["pivot"] = JsonCodec.V3ToArray(pivot),
                            ["eulerDeg"] = JsonCodec.V3ToArray(eulerDeg)
                        };
                    });
                }

                case "scale":
                {
                    V3 scale = args.GetV3("scale");
                    if (scale == null)
                        throw new BridgeException("INVALID_PARAMS", "Missing required vec3 parameter 'scale'.");
                    V3 pivotArg = args.GetV3("pivot");
                    string[] entities = args.GetStringArray("entities") ?? new[] { "vertex" };
                    int[] explicitIndices = args.GetIntArray("indices");

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        V3 pivot = pivotArg ?? ComputeTargetCentroid(ctx, pmx, entities, explicitIndices);

                        var scaled = new Dictionary<string, object>();
                        int total = 0;

                        foreach (var rawEnt in entities)
                        {
                            string ent = (rawEnt ?? "").Trim().ToLowerInvariant();
                            int[] idxs = explicitIndices ?? GetSelectedIndices(ctx, ent);
                            int cnt = 0;

                            if (ent == "vertex")
                            {
                                for (int i = 0; i < idxs.Length; i++)
                                {
                                    int idx = idxs[i];
                                    if (idx < 0 || idx >= pmx.Vertex.Count) continue;
                                    var v = pmx.Vertex[idx];
                                    v.Position = ScaleAround(v.Position, pivot, scale);
                                    if (v.SDEF)
                                    {
                                        v.SDEF_C = ScaleAround(v.SDEF_C, pivot, scale);
                                        v.SDEF_R0 = ScaleAround(v.SDEF_R0, pivot, scale);
                                        v.SDEF_R1 = ScaleAround(v.SDEF_R1, pivot, scale);
                                    }
                                    cnt++;
                                }
                            }
                            else if (ent == "bone")
                            {
                                for (int i = 0; i < idxs.Length; i++)
                                {
                                    int idx = idxs[i];
                                    if (idx < 0 || idx >= pmx.Bone.Count) continue;
                                    var b = pmx.Bone[idx];
                                    b.Position = ScaleAround(b.Position, pivot, scale);
                                    if (b.ToBone == null && b.ToOffset != null)
                                        b.ToOffset = new V3(b.ToOffset.X * scale.X, b.ToOffset.Y * scale.Y, b.ToOffset.Z * scale.Z);
                                    cnt++;
                                }
                            }
                            else if (ent == "body")
                            {
                                for (int i = 0; i < idxs.Length; i++)
                                {
                                    int idx = idxs[i];
                                    if (idx < 0 || idx >= pmx.Body.Count) continue;
                                    var rb = pmx.Body[idx];
                                    rb.Position = ScaleAround(rb.Position, pivot, scale);
                                    if (rb.BoxSize != null)
                                        rb.BoxSize = new V3(rb.BoxSize.X * Math.Abs(scale.X), rb.BoxSize.Y * Math.Abs(scale.Y), rb.BoxSize.Z * Math.Abs(scale.Z));
                                    cnt++;
                                }
                            }
                            else if (ent == "joint")
                            {
                                for (int i = 0; i < idxs.Length; i++)
                                {
                                    int idx = idxs[i];
                                    if (idx < 0 || idx >= pmx.Joint.Count) continue;
                                    pmx.Joint[idx].Position = ScaleAround(pmx.Joint[idx].Position, pivot, scale);
                                    cnt++;
                                }
                            }

                            scaled[ent] = cnt;
                            total += cnt;
                        }

                        if (total > 0)
                            CommitEntities(ctx, pmx, entities);

                        return new Dictionary<string, object>
                        {
                            ["scaled"] = scaled,
                            ["totalScaled"] = total,
                            ["pivot"] = JsonCodec.V3ToArray(pivot),
                            ["scale"] = JsonCodec.V3ToArray(scale)
                        };
                    });
                }

                case "mirror_selection":
                {
                    string axis = (args.GetString("axis", "x") ?? "x").Trim().ToLowerInvariant();
                    if (axis != "x" && axis != "y" && axis != "z")
                        throw new BridgeException("INVALID_PARAMS", "axis must be 'x', 'y', or 'z'.");
                    float planeOffset = args.GetFloat("planeOffset", 0f);
                    bool flipFaces = args.GetBool("flipFaces", true);
                    int[] explicitIndices = args.GetIntArray("indices");

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        int[] idxs = explicitIndices ?? GetSelectedIndices(ctx, "vertex");
                        var mirroredVerts = new HashSet<IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);

                        Func<V3, V3> mirrorPt = p =>
                        {
                            if (p == null) return new V3(0f, 0f, 0f);
                            switch (axis)
                            {
                                case "y": return new V3(p.X, 2f * planeOffset - p.Y, p.Z);
                                case "z": return new V3(p.X, p.Y, 2f * planeOffset - p.Z);
                                default: return new V3(2f * planeOffset - p.X, p.Y, p.Z);
                            }
                        };

                        for (int i = 0; i < idxs.Length; i++)
                        {
                            int idx = idxs[i];
                            if (idx < 0 || idx >= pmx.Vertex.Count) continue;
                            var v = pmx.Vertex[idx];
                            v.Position = mirrorPt(v.Position);
                            v.Normal = MetaFileModelHandlers.MirrorV3(v.Normal, axis);
                            if (v.SDEF)
                            {
                                v.SDEF_C = mirrorPt(v.SDEF_C);
                                v.SDEF_R0 = mirrorPt(v.SDEF_R0);
                                v.SDEF_R1 = mirrorPt(v.SDEF_R1);
                            }
                            mirroredVerts.Add(v);
                        }

                        int flippedCount = 0;
                        if (flipFaces && mirroredVerts.Count > 0)
                        {
                            for (int mi = 0; mi < pmx.Material.Count; mi++)
                            {
                                var faces = pmx.Material[mi].Faces;
                                for (int fi = 0; fi < faces.Count; fi++)
                                {
                                    var f = faces[fi];
                                    if (mirroredVerts.Contains(f.Vertex1) && mirroredVerts.Contains(f.Vertex2) && mirroredVerts.Contains(f.Vertex3))
                                    {
                                        var tmp = f.Vertex2;
                                        f.Vertex2 = f.Vertex3;
                                        f.Vertex3 = tmp;
                                        flippedCount++;
                                    }
                                }
                            }
                        }

                        if (mirroredVerts.Count > 0)
                        {
                            ctx.CommitPmx(
                                pmx,
                                flippedCount > 0 ? PmxUpdateObject.All : PmxUpdateObject.Vertex,
                                null,
                                flippedCount > 0 ? UpdateObject.All : UpdateObject.Vertex,
                                flippedCount > 0 ? ModelRefreshKind.All : ModelRefreshKind.Vertex);
                        }

                        return new Dictionary<string, object>
                        {
                            ["mirroredVertices"] = mirroredVerts.Count,
                            ["flippedFaces"] = flippedCount,
                            ["axis"] = axis,
                            ["planeOffset"] = planeOffset
                        };
                    });
                }

                case "move_along_normal":
                {
                    float distance = args.RequireFloat("distance");
                    int[] explicitIndices = args.GetIntArray("indices");

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        int[] idxs = explicitIndices ?? GetSelectedIndices(ctx, "vertex");
                        int moved = 0;

                        for (int i = 0; i < idxs.Length; i++)
                        {
                            int idx = idxs[i];
                            if (idx < 0 || idx >= pmx.Vertex.Count) continue;
                            var v = pmx.Vertex[idx];
                            if (v.Normal == null) continue;
                            float len = v.Normal.Length();
                            if (len < 1e-6f) continue;
                            float s = distance / len;
                            v.Position = new V3(
                                v.Position.X + v.Normal.X * s,
                                v.Position.Y + v.Normal.Y * s,
                                v.Position.Z + v.Normal.Z * s);
                            moved++;
                        }

                        if (moved > 0)
                            ctx.CommitPmx(pmx, PmxUpdateObject.Vertex, null, UpdateObject.Vertex, ModelRefreshKind.Vertex);

                        return new Dictionary<string, object>
                        {
                            ["movedVertices"] = moved,
                            ["distance"] = distance
                        };
                    });
                }

                case "align":
                {
                    string axis = args.RequireString("axis").Trim().ToLowerInvariant();
                    if (axis != "x" && axis != "y" && axis != "z")
                        throw new BridgeException("INVALID_PARAMS", "axis must be 'x', 'y', or 'z'.");
                    string mode = (args.GetString("mode", "center") ?? "center").Trim().ToLowerInvariant();
                    float? explicitVal = args.GetNullableFloat("value");
                    int[] explicitIndices = args.GetIntArray("indices");

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        int[] idxs = explicitIndices ?? GetSelectedIndices(ctx, "vertex");
                        var valid = new List<int>(idxs.Length);
                        float minV = float.MaxValue, maxV = float.MinValue;
                        double sum = 0;

                        for (int i = 0; i < idxs.Length; i++)
                        {
                            int idx = idxs[i];
                            if (idx < 0 || idx >= pmx.Vertex.Count) continue;
                            valid.Add(idx);
                            float c = GetAxis(pmx.Vertex[idx].Position, axis);
                            if (c < minV) minV = c;
                            if (c > maxV) maxV = c;
                            sum += c;
                        }

                        if (valid.Count == 0)
                        {
                            return new Dictionary<string, object>
                            {
                                ["alignedVertices"] = 0,
                                ["axis"] = axis,
                                ["mode"] = mode
                            };
                        }

                        float targetVal;
                        switch (mode)
                        {
                            case "min": targetVal = minV; break;
                            case "max": targetVal = maxV; break;
                            case "center": targetVal = (minV + maxV) * 0.5f; break;
                            case "average": case "mean": targetVal = (float)(sum / valid.Count); break;
                            case "value":
                                if (!explicitVal.HasValue)
                                    throw new BridgeException("INVALID_PARAMS", "mode='value' requires 'value' parameter.");
                                targetVal = explicitVal.Value;
                                break;
                            default:
                                throw new BridgeException("INVALID_PARAMS", "Unknown align mode '" + mode + "'.");
                        }

                        for (int i = 0; i < valid.Count; i++)
                        {
                            var v = pmx.Vertex[valid[i]];
                            v.Position = SetAxis(v.Position, axis, targetVal);
                        }

                        ctx.CommitPmx(pmx, PmxUpdateObject.Vertex, null, UpdateObject.Vertex, ModelRefreshKind.Vertex);
                        return new Dictionary<string, object>
                        {
                            ["alignedVertices"] = valid.Count,
                            ["axis"] = axis,
                            ["mode"] = mode,
                            ["targetValue"] = targetVal
                        };
                    });
                }

                case "pose_set_bone":
                {
                    object boneKey = args.GetRaw("bone");
                    if (boneKey == null)
                        throw new BridgeException("INVALID_PARAMS", "Missing required parameter 'bone'.");
                    V3 trans = args.GetV3("translation");
                    V3 rotDeg = args.GetV3("rotationDeg");
                    V4 rotQuat = args.GetV4("rotationQuat");

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var map = PmxIndexMap.Build(pmx);
                        int boneIdx = map.ResolveBone(boneKey, true);

                        var tv = ctx.Connector.View.TransformView;
                        EnsureTransformViewVisible(ctx, tv);
                        tv.SelectedBoneIndex = boneIdx;

                        if (trans != null)
                        {
                            tv.BoneTranslate_XYZ = ctx.Host.Builder.SC.V3(trans.X, trans.Y, trans.Z);
                            tv.BoneTranslate();
                        }

                        if (rotDeg == null && rotQuat != null)
                        {
                            var q = new Q();
                            q.FromV4(rotQuat);
                            rotDeg = q.ToDeg();
                        }
                        if (rotDeg != null)
                        {
                            tv.BoneRotate_XYZ = ctx.Host.Builder.SC.V3(rotDeg.X, rotDeg.Y, rotDeg.Z);
                            tv.BoneRotate();
                        }

                        tv.UpdateView();
                        return new Dictionary<string, object>
                        {
                            ["boneIndex"] = boneIdx,
                            ["boneName"] = pmx.Bone[boneIdx].Name ?? "",
                            ["translation"] = trans != null ? JsonCodec.V3ToArray(trans) : null,
                            ["rotationDeg"] = rotDeg != null ? JsonCodec.V3ToArray(rotDeg) : null
                        };
                    });
                }

                case "pose_set_morph":
                {
                    object morphKey = args.GetRaw("morph");
                    if (morphKey == null)
                        throw new BridgeException("INVALID_PARAMS", "Missing required parameter 'morph'.");
                    float weight = args.RequireFloat("weight");

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var map = PmxIndexMap.Build(pmx);
                        int morphIdx = map.ResolveMorph(morphKey, true);

                        var tv = ctx.Connector.View.TransformView;
                        bool wasVisible = tv.Visible;
                        EnsureTransformViewVisible(ctx, tv);
                        if (!wasVisible)
                        {
                            tv.UpdateView();
                            Application.DoEvents();
                        }

                        if (!tv.MorphChecker)
                            tv.MorphChecker = true;
                        tv.SelectedMorphIndex = morphIdx;
                        if (tv.SelectedMorphIndex != morphIdx)
                        {
                            tv.UpdateView();
                            Application.DoEvents();
                            tv.SelectedMorphIndex = morphIdx;
                        }

                        tv.MorphValue = weight;
                        tv.UpdateView();
                        if (Math.Abs(tv.MorphValue - weight) > 1e-4f)
                        {
                            tv.MorphValue = weight;
                        }
                        Application.DoEvents();

                        return new Dictionary<string, object>
                        {
                            ["morphIndex"] = morphIdx,
                            ["morphName"] = pmx.Morph[morphIdx].Name ?? "",
                            ["weight"] = weight
                        };
                    });
                }

                case "pose_load_vpd":
                {
                    string path = args.RequireString("path");
                    if (!File.Exists(path))
                        throw new BridgeException("FILE_NOT_FOUND", "VPD file not found: " + path);

                    return ctx.RunOnUi(() =>
                    {
                        var tv = ctx.Connector.View.TransformView;
                        EnsureTransformViewVisible(ctx, tv);
                        bool ok = tv.SetVpd(path);
                        tv.UpdateView();
                        return new Dictionary<string, object>
                        {
                            ["loaded"] = ok,
                            ["path"] = path
                        };
                    });
                }

                case "pose_load_vmd":
                {
                    string path = args.RequireString("path");
                    if (!File.Exists(path))
                        throw new BridgeException("FILE_NOT_FOUND", "VMD file not found: " + path);
                    int frame = Math.Max(0, args.GetInt("frame", 0));

                    return ctx.RunOnUi(() =>
                    {
                        var tv = ctx.Connector.View.TransformView;
                        EnsureTransformViewVisible(ctx, tv);
                        bool ok = ctx.Reflection.TransformViewLoadVmd(tv, path);
                        if (!ok)
                            throw new BridgeException("OPERATION_FAILED", "Could not load VMD into TransformView.");
                        ctx.Reflection.TransformViewUpdateMotionFrame(
                            tv,
                            frame,
                            out int appliedInternalFrame,
                            out int frameScale,
                            out int lastVmdFrame);
                        tv.UpdateView();
                        int effectiveVmdFrame = frameScale > 0 ? (appliedInternalFrame / frameScale) : frame;
                        return new Dictionary<string, object>
                        {
                            ["loaded"] = true,
                            ["path"] = path,
                            ["frame"] = effectiveVmdFrame,
                            ["requestedFrame"] = frame,
                            ["internalFrame"] = appliedInternalFrame,
                            ["frameScale"] = frameScale,
                            ["lastFrame"] = lastVmdFrame
                        };
                    });
                }

                case "pose_reset":
                    return ctx.RunOnUi(() =>
                    {
                        var tv = ctx.Connector.View.TransformView;
                        tv.ResetTransform();
                        tv.UpdateView();
                        return new Dictionary<string, object>
                        {
                            ["reset"] = true
                        };
                    });

                case "pose_bake_mesh":
                {
                    bool updateNormals = args.GetBool("updateNormals", true);
                    return ctx.RunOnUi(() =>
                    {
                        var tv = ctx.Connector.View.TransformView;
                        object shaped = ctx.Reflection.TransformViewGetTransformedShapePmx(tv);
                        if (shaped == null)
                            throw new BridgeException("OPERATION_FAILED", "TransformView did not return a transformed shape PMX. Ensure TransformView is open.");

                        var pmx = ctx.GetWorkingPmx();
                        int baked = 0;

                        if (shaped is IPXPmx shapedPmx)
                        {
                            int n = Math.Min(pmx.Vertex.Count, shapedPmx.Vertex.Count);
                            for (int i = 0; i < n; i++)
                            {
                                pmx.Vertex[i].Position = shapedPmx.Vertex[i].Position.Clone();
                                if (updateNormals && shapedPmx.Vertex[i].Normal != null)
                                    pmx.Vertex[i].Normal = shapedPmx.Vertex[i].Normal.Clone();
                                baked++;
                            }
                        }
                        else
                        {
                            var vertsObj = ctx.Reflection.GetPropOrField(shaped, "Vertex") as IList;
                            if (vertsObj == null)
                                throw new BridgeException("OPERATION_FAILED", "Could not read vertices from transformed shape.");
                            int n = Math.Min(pmx.Vertex.Count, vertsObj.Count);
                            for (int i = 0; i < n; i++)
                            {
                                var sv = vertsObj[i];
                                var posObj = ctx.Reflection.GetPropOrField(sv, "Position");
                                if (TryReadVector3(ctx, posObj, out float px, out float py, out float pz))
                                {
                                    pmx.Vertex[i].Position = new V3(px, py, pz);
                                    baked++;
                                }
                                if (updateNormals)
                                {
                                    var normObj = ctx.Reflection.GetPropOrField(sv, "Normal");
                                    if (TryReadVector3(ctx, normObj, out float nx, out float ny, out float nz))
                                        pmx.Vertex[i].Normal = new V3(nx, ny, nz);
                                }
                            }
                        }

                        if (baked > 0)
                            ctx.CommitPmx(pmx, PmxUpdateObject.Vertex, null, UpdateObject.Vertex, ModelRefreshKind.Vertex);

                        return new Dictionary<string, object>
                        {
                            ["bakedVertices"] = baked,
                            ["updateNormals"] = updateNormals
                        };
                    });
                }

                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'transform." + action + "'.");
            }
        }

        // =====================================================================
        // Helpers
        // =====================================================================

        internal static int[] GetSelectedIndices(BridgeContext ctx, string entity)
        {
            var view = ctx.Connector.View.PmxView;
            var form = ctx.Connector.Form;
            switch (entity)
            {
                case "vertex": return view.GetSelectedVertexIndices() ?? new int[0];
                case "face": return view.GetSelectedFaceIndices() ?? new int[0];
                case "material": return form.GetSelectedMaterialIndices() ?? new int[0];
                case "bone": return view.GetSelectedBoneIndices() ?? new int[0];
                case "morph":
                {
                    int idx = form.SelectedExpressionIndex;
                    return idx >= 0 ? new[] { idx } : new int[0];
                }
                case "body": return view.GetSelectedBodyIndices() ?? new int[0];
                case "joint": return view.GetSelectedJointIndices() ?? new int[0];
                default:
                    throw new BridgeException("INVALID_PARAMS", "Unsupported selection entity '" + entity + "'.");
            }
        }

        internal static void SetSelectedIndices(BridgeContext ctx, string entity, int[] indices)
        {
            var arr = indices ?? new int[0];
            var view = ctx.Connector.View.PmxView;
            var form = ctx.Connector.Form;
            switch (entity)
            {
                case "vertex": view.SetSelectedVertexIndices(arr); break;
                case "face": view.SetSelectedFaceIndices(arr); break;
                case "material": form.SetSelectedMaterialIndices(arr); break;
                case "bone": view.SetSelectedBoneIndices(arr); break;
                case "morph":
                    form.SelectedExpressionIndex = arr.Length > 0 ? arr[0] : -1;
                    break;
                case "body": view.SetSelectedBodyIndices(arr); break;
                case "joint": view.SetSelectedJointIndices(arr); break;
                default:
                    throw new BridgeException("INVALID_PARAMS", "Unsupported selection entity '" + entity + "'.");
            }
        }

        private static int GetEntityCount(IPXPmx pmx, PmxIndexMap map, string entity)
        {
            switch (entity)
            {
                case "vertex": return pmx.Vertex.Count;
                case "face": return map.TotalFaceCount;
                case "material": return pmx.Material.Count;
                case "bone": return pmx.Bone.Count;
                case "morph": return pmx.Morph.Count;
                case "body": return pmx.Body.Count;
                case "joint": return pmx.Joint.Count;
                default: return 0;
            }
        }

        private static int[] ApplySelectionMode(int[] current, int[] incoming, string mode, int maxCount)
        {
            var set = new HashSet<int>();
            if (mode == "add" || mode == "remove")
            {
                if (current != null)
                {
                    for (int i = 0; i < current.Length; i++)
                    {
                        if (current[i] >= 0 && current[i] < maxCount) set.Add(current[i]);
                    }
                }
            }

            if (incoming != null)
            {
                for (int i = 0; i < incoming.Length; i++)
                {
                    int idx = incoming[i];
                    if (idx < 0 || idx >= maxCount) continue;
                    if (mode == "remove") set.Remove(idx);
                    else set.Add(idx);
                }
            }

            return ToSortedArray(set);
        }

        private static void CollectMorphTargets(
            IPXMorph morph,
            PmxIndexMap map,
            HashSet<int> verts,
            HashSet<int> bones,
            HashSet<int> mats,
            HashSet<int> bodies,
            HashSet<IPXMorph> visited)
        {
            if (morph == null || !visited.Add(morph)) return;
            for (int i = 0; i < morph.Offsets.Count; i++)
            {
                var off = morph.Offsets[i];
                if (off is IPXVertexMorphOffset vmo)
                {
                    int vi = map.IndexOf(vmo.Vertex);
                    if (vi >= 0) verts.Add(vi);
                }
                else if (off is IPXUVMorphOffset uvmo)
                {
                    int vi = map.IndexOf(uvmo.Vertex);
                    if (vi >= 0) verts.Add(vi);
                }
                else if (off is IPXBoneMorphOffset bmo)
                {
                    int bi = map.IndexOf(bmo.Bone);
                    if (bi >= 0) bones.Add(bi);
                }
                else if (off is IPXMaterialMorphOffset mmo)
                {
                    int mi = map.IndexOf(mmo.Material);
                    if (mi >= 0) mats.Add(mi);
                }
                else if (off is IPXImpulseMorphOffset imo)
                {
                    int rbi = map.IndexOf(imo.Body);
                    if (rbi >= 0) bodies.Add(rbi);
                }
                else if (off is IPXGroupMorphOffset gmo && gmo.Morph != null)
                {
                    CollectMorphTargets(gmo.Morph, map, verts, bones, mats, bodies, visited);
                }
            }
        }

        internal static float GetVertexBoneWeight(IPXVertex v, IPXBone bone)
        {
            if (v == null || bone == null) return 0f;
            float w = 0f;
            if (ReferenceEquals(v.Bone1, bone)) w += v.Weight1;
            if (ReferenceEquals(v.Bone2, bone)) w += v.Weight2;
            if (ReferenceEquals(v.Bone3, bone)) w += v.Weight3;
            if (ReferenceEquals(v.Bone4, bone)) w += v.Weight4;
            return w;
        }

        private static void CommitEntities(BridgeContext ctx, IPXPmx pmx, string[] entities)
        {
            if (entities.Length == 1)
            {
                string e = (entities[0] ?? "").Trim().ToLowerInvariant();
                if (e == "vertex")
                {
                    ctx.CommitPmx(pmx, PmxUpdateObject.Vertex, null, UpdateObject.Vertex, ModelRefreshKind.Vertex);
                    return;
                }
                if (e == "bone")
                {
                    ctx.CommitPmx(pmx, PmxUpdateObject.Bone, null, UpdateObject.Bone, ModelRefreshKind.Bone);
                    return;
                }
                if (e == "body")
                {
                    ctx.CommitPmx(pmx, PmxUpdateObject.Body, null, UpdateObject.Body, ModelRefreshKind.Body);
                    return;
                }
                if (e == "joint")
                {
                    ctx.CommitPmx(pmx, PmxUpdateObject.Joint, null, UpdateObject.Joint, ModelRefreshKind.Joint);
                    return;
                }
            }
            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);
        }

        private static V3 ComputeTargetCentroid(BridgeContext ctx, IPXPmx pmx, string[] entities, int[] explicitIndices)
        {
            double sx = 0, sy = 0, sz = 0;
            int count = 0;
            Action<V3> add = p =>
            {
                if (p == null) return;
                sx += p.X; sy += p.Y; sz += p.Z;
                count++;
            };

            foreach (var rawEnt in entities)
            {
                string ent = (rawEnt ?? "").Trim().ToLowerInvariant();
                int[] idxs = explicitIndices ?? GetSelectedIndices(ctx, ent);
                for (int i = 0; i < idxs.Length; i++)
                {
                    int idx = idxs[i];
                    if (ent == "vertex" && idx >= 0 && idx < pmx.Vertex.Count) add(pmx.Vertex[idx].Position);
                    else if (ent == "bone" && idx >= 0 && idx < pmx.Bone.Count) add(pmx.Bone[idx].Position);
                    else if (ent == "body" && idx >= 0 && idx < pmx.Body.Count) add(pmx.Body[idx].Position);
                    else if (ent == "joint" && idx >= 0 && idx < pmx.Joint.Count) add(pmx.Joint[idx].Position);
                }
            }

            if (count == 0) return new V3(0f, 0f, 0f);
            return new V3((float)(sx / count), (float)(sy / count), (float)(sz / count));
        }

        private static void EnsureTransformViewVisible(BridgeContext ctx, PEPlugin.View.IPETransformViewConnector tv)
        {
            if (tv == null) return;
            bool wasVisible = tv.Visible;
            if (!wasVisible)
                tv.Visible = true;
            var form = tv as Form;
            if (form != null && !form.IsDisposed)
            {
                if (!form.Visible) form.Visible = true;
                if (form.WindowState == FormWindowState.Minimized)
                    ctx.Reflection.RestoreWindowNoActivate(form);
            }
            if (!wasVisible)
                Application.DoEvents();
        }

        private static bool TryReadVector3(BridgeContext ctx, object vecObj, out float x, out float y, out float z)
        {
            x = y = z = 0f;
            if (vecObj == null) return false;
            if (vecObj is V3 v3) { x = v3.X; y = v3.Y; z = v3.Z; return true; }
            if (vecObj is IPEVector3 iv3) { x = iv3.X; y = iv3.Y; z = iv3.Z; return true; }
            object ox = ctx.Reflection.GetPropOrField(vecObj, "X");
            object oy = ctx.Reflection.GetPropOrField(vecObj, "Y");
            object oz = ctx.Reflection.GetPropOrField(vecObj, "Z");
            if (JsonCodec.TryToFloat(ox, out x) && JsonCodec.TryToFloat(oy, out y) && JsonCodec.TryToFloat(oz, out z))
                return true;
            return false;
        }

        private static V3 AddV3(V3 a, V3 b)
        {
            if (a == null) return new V3(b.X, b.Y, b.Z);
            return new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        }

        private static V3 ScaleAround(V3 p, V3 pivot, V3 s)
        {
            if (p == null) return new V3(0f, 0f, 0f);
            return new V3(
                pivot.X + (p.X - pivot.X) * s.X,
                pivot.Y + (p.Y - pivot.Y) * s.Y,
                pivot.Z + (p.Z - pivot.Z) * s.Z);
        }

        private static float DegToRad(float deg) => (float)(deg * Math.PI / 180.0);

        private static float[,] BuildEulerMatrixDeg(float rxDeg, float ryDeg, float rzDeg)
        {
            double rx = rxDeg * Math.PI / 180.0;
            double ry = ryDeg * Math.PI / 180.0;
            double rz = rzDeg * Math.PI / 180.0;

            double cx = Math.Cos(rx), sx = Math.Sin(rx);
            double cy = Math.Cos(ry), sy = Math.Sin(ry);
            double cz = Math.Cos(rz), sz = Math.Sin(rz);

            // R = Rz * Ry * Rx
            return new float[,]
            {
                { (float)(cy * cz), (float)(sx * sy * cz - cx * sz), (float)(cx * sy * cz + sx * sz) },
                { (float)(cy * sz), (float)(sx * sy * sz + cx * cz), (float)(cx * sy * sz - sx * cz) },
                { (float)(-sy),     (float)(sx * cy),                (float)(cx * cy)                }
            };
        }

        private static V3 MulMat3(float[,] m, V3 v)
        {
            if (v == null) return new V3(0f, 0f, 0f);
            return new V3(
                m[0, 0] * v.X + m[0, 1] * v.Y + m[0, 2] * v.Z,
                m[1, 0] * v.X + m[1, 1] * v.Y + m[1, 2] * v.Z,
                m[2, 0] * v.X + m[2, 1] * v.Y + m[2, 2] * v.Z);
        }

        private static V3 RotateAround(V3 p, V3 pivot, float[,] rot)
        {
            if (p == null) return new V3(0f, 0f, 0f);
            var rel = new V3(p.X - pivot.X, p.Y - pivot.Y, p.Z - pivot.Z);
            var r = MulMat3(rot, rel);
            return new V3(pivot.X + r.X, pivot.Y + r.Y, pivot.Z + r.Z);
        }

        private static float GetAxis(V3 p, string axis)
        {
            if (p == null) return 0f;
            if (axis == "y") return p.Y;
            if (axis == "z") return p.Z;
            return p.X;
        }

        private static V3 SetAxis(V3 p, string axis, float val)
        {
            if (p == null) p = new V3(0f, 0f, 0f);
            if (axis == "y") return new V3(p.X, val, p.Z);
            if (axis == "z") return new V3(p.X, p.Y, val);
            return new V3(val, p.Y, p.Z);
        }

        private static int[] ToSortedArray(HashSet<int> set)
        {
            var arr = new int[set.Count];
            set.CopyTo(arr);
            Array.Sort(arr);
            return arr;
        }

        private static int[] SliceInts(int[] arr, int offset, int limit)
        {
            if (arr == null || arr.Length == 0 || offset >= arr.Length)
                return new int[0];
            int count = Math.Min(limit, arr.Length - offset);
            var res = new int[count];
            Array.Copy(arr, offset, res, 0, count);
            return res;
        }
    }
}
