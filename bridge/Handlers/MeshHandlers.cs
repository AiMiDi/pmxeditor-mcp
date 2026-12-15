using System;
using System.Collections;
using System.Collections.Generic;
using PEPlugin.Pmd;
using PEPlugin.Pmx;
using PEPlugin.SDX;
using PmxAgentBridge.Core;
using PmxAgentBridge.Server;

namespace PmxAgentBridge.Handlers
{
    public sealed class MeshHandlers : IOperationHandler
    {
        public string[] Domains => new[] { "vertex", "face", "material" };

        public object Handle(string domain, string action, BridgeContext ctx, JsonArgs args)
        {
            switch (domain)
            {
                case "vertex":
                    return HandleVertex(action, ctx, args);
                case "face":
                    return HandleFace(action, ctx, args);
                case "material":
                    return HandleMaterial(action, ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_DOMAIN", "MeshHandlers does not handle domain '" + domain + "'.");
            }
        }

        // =====================================================================
        // DOMAIN: vertex
        // =====================================================================

        private object HandleVertex(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "list": return VertexList(ctx, args);
                case "get": return VertexGet(ctx, args);
                case "create": return VertexCreate(ctx, args);
                case "update": return VertexUpdate(ctx, args);
                case "delete": return VertexDelete(ctx, args);
                case "get_weights": return VertexGetWeights(ctx, args);
                case "set_weights": return VertexSetWeights(ctx, args);
                case "normalize_weights": return VertexNormalizeWeights(ctx, args);
                case "normalize_sdef": return VertexNormalizeSdef(ctx, args);
                case "repair_normals": return VertexRepairNormals(ctx, args);
                case "merge_near": return VertexMergeNear(ctx, args);
                case "split_shared": return VertexSplitShared(ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'vertex." + action + "'.");
            }
        }

        private object VertexList(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            string detail = ctx.Fold.Detail;

            bool hasFilter = args.Has("material") || args.Has("bone") || args.GetBool("selectedOnly", false) || args.Has("indices");
            if (!hasFilter)
            {
                return ResponseShaper.Paginate(
                    pmx.Vertex,
                    ctx.Fold,
                    (v, idx) => SerializeVertex(v, idx, map, pmx.Header.UVACount, detail),
                    "vertex");
            }

            HashSet<int> matVerts = null;
            if (args.Has("material"))
            {
                int mi = map.ResolveMaterial(args.GetRaw("material"));
                matVerts = new HashSet<int>();
                var faces = pmx.Material[mi].Faces;
                for (int i = 0; i < faces.Count; i++)
                {
                    var f = faces[i];
                    if (f == null) continue;
                    int a = map.IndexOf(f.Vertex1); if (a >= 0) matVerts.Add(a);
                    int b = map.IndexOf(f.Vertex2); if (b >= 0) matVerts.Add(b);
                    int c = map.IndexOf(f.Vertex3); if (c >= 0) matVerts.Add(c);
                }
            }

            IPXBone filterBone = null;
            float minWeight = args.GetFloat("minWeight", 0.001f);
            if (args.Has("bone"))
            {
                filterBone = map.ResolveBoneObj(args.GetRaw("bone"));
            }

            HashSet<int> selectedSet = null;
            if (args.GetBool("selectedOnly", false))
            {
                var sel = ctx.RunOnUi(() => ctx.Connector.View.PmxView.GetSelectedVertexIndices()) ?? new int[0];
                selectedSet = new HashSet<int>(sel);
            }

            HashSet<int> explicitIndices = null;
            if (args.Has("indices"))
            {
                var idxArr = args.GetIntArray("indices");
                if (idxArr != null) explicitIndices = new HashSet<int>(idxArr);
            }

            var filtered = new List<KeyValuePair<int, IPXVertex>>();
            for (int i = 0; i < pmx.Vertex.Count; i++)
            {
                if (explicitIndices != null && !explicitIndices.Contains(i)) continue;
                if (selectedSet != null && !selectedSet.Contains(i)) continue;
                if (matVerts != null && !matVerts.Contains(i)) continue;
                var v = pmx.Vertex[i];
                if (filterBone != null && GetBoneWeightOnVertex(v, filterBone) < minWeight) continue;
                filtered.Add(new KeyValuePair<int, IPXVertex>(i, v));
            }

            return ResponseShaper.PaginateIndexed(
                filtered,
                ctx.Fold,
                (v, idx) => SerializeVertex(v, idx, map, pmx.Header.UVACount, detail),
                "vertex");
        }

        private object VertexGet(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            string detail = args.Has("detail") ? ctx.Fold.Detail : "full";

            var indices = args.GetIntArray("indices");
            if (indices != null && indices.Length > 0)
            {
                var items = new List<object>(indices.Length);
                for (int i = 0; i < indices.Length; i++)
                {
                    int idx = indices[i];
                    ValidateRange(idx, pmx.Vertex.Count, "vertex");
                    var row = SerializeVertex(pmx.Vertex[idx], idx, map, pmx.Header.UVACount, detail);
                    if (ctx.Fold.Fields != null && ctx.Fold.Fields.Length > 0)
                        row = ResponseShaper.Project(row, ctx.Fold.Fields);
                    items.Add(row);
                }
                return new Dictionary<string, object>
                {
                    ["count"] = items.Count,
                    ["items"] = items
                };
            }

            int single = args.RequireInt("index");
            ValidateRange(single, pmx.Vertex.Count, "vertex");
            var dict = SerializeVertex(pmx.Vertex[single], single, map, pmx.Header.UVACount, detail);
            if (ctx.Fold.Fields != null && ctx.Fold.Fields.Length > 0)
                dict = ResponseShaper.Project(dict, ctx.Fold.Fields);
            return dict;
        }

        private object VertexCreate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);

            var batch = args.GetArgsList("items") ?? args.GetArgsList("vertices");
            var createdIndices = new List<int>();

            if (batch != null && batch.Count > 0)
            {
                for (int i = 0; i < batch.Count; i++)
                {
                    var v = CreateVertexFromArgs(ctx, map, batch[i]);
                    pmx.Vertex.Add(v);
                    createdIndices.Add(pmx.Vertex.Count - 1);
                }
            }
            else
            {
                var v = CreateVertexFromArgs(ctx, map, args);
                int? insertAt = args.GetNullableInt("insertAt");
                if (insertAt.HasValue && insertAt.Value >= 0 && insertAt.Value <= pmx.Vertex.Count)
                {
                    pmx.Vertex.Insert(insertAt.Value, v);
                    createdIndices.Add(insertAt.Value);
                }
                else
                {
                    pmx.Vertex.Add(v);
                    createdIndices.Add(pmx.Vertex.Count - 1);
                }
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.Vertex, null, UpdateObject.Vertex, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["index"] = createdIndices.Count > 0 ? createdIndices[0] : -1,
                ["indices"] = createdIndices.ToArray(),
                ["count"] = createdIndices.Count,
                ["totalVertices"] = pmx.Vertex.Count
            };
        }

        private object VertexUpdate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var updated = new List<int>();
            bool weightsTouched = false;

            var batch = args.GetArgsList("items");
            if (batch != null && batch.Count > 0)
            {
                for (int i = 0; i < batch.Count; i++)
                {
                    var item = batch[i];
                    int idx = item.RequireInt("index");
                    ValidateRange(idx, pmx.Vertex.Count, "vertex");
                    if (ApplyVertexProps(pmx.Vertex[idx], map, item))
                        weightsTouched = true;
                    updated.Add(idx);
                }
            }
            else
            {
                var multi = args.GetIntArray("indices");
                if (multi != null && multi.Length > 0)
                {
                    for (int i = 0; i < multi.Length; i++)
                    {
                        int idx = multi[i];
                        ValidateRange(idx, pmx.Vertex.Count, "vertex");
                        if (ApplyVertexProps(pmx.Vertex[idx], map, args))
                            weightsTouched = true;
                        updated.Add(idx);
                    }
                }
                else
                {
                    int idx = args.RequireInt("index");
                    ValidateRange(idx, pmx.Vertex.Count, "vertex");
                    if (ApplyVertexProps(pmx.Vertex[idx], map, args))
                        weightsTouched = true;
                    updated.Add(idx);
                }
            }

            var updatedArr = updated.ToArray();
            ctx.CommitPmx(
                pmx,
                PmxUpdateObject.Vertex,
                updatedArr.Length <= 5000 ? updatedArr : null,
                UpdateObject.Vertex,
                weightsTouched ? ModelRefreshKind.All : ModelRefreshKind.Vertex);

            return new Dictionary<string, object>
            {
                ["updated"] = updatedArr.Length,
                ["indices"] = updatedArr
            };
        }

        private object VertexDelete(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var targetIndices = ResolveTargetVertexIndices(ctx, pmx, args, requiredIfEmpty: true);
            if (targetIndices.Count == 0)
            {
                return new Dictionary<string, object>
                {
                    ["deletedVertices"] = 0,
                    ["removedFaces"] = 0,
                    ["removedMorphOffsets"] = 0,
                    ["removedSoftBodyRefs"] = 0,
                    ["remainingVertices"] = pmx.Vertex.Count
                };
            }

            var toDelete = new HashSet<IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
            foreach (int idx in targetIndices)
            {
                ValidateRange(idx, pmx.Vertex.Count, "vertex");
                if (pmx.Vertex[idx] != null)
                    toDelete.Add(pmx.Vertex[idx]);
            }

            int removedFaces, removedMorphOffsets, removedSoftBodyRefs;
            DeleteVerticesCascade(pmx, toDelete, out removedFaces, out removedMorphOffsets, out removedSoftBodyRefs);

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["deletedVertices"] = toDelete.Count,
                ["removedFaces"] = removedFaces,
                ["removedMorphOffsets"] = removedMorphOffsets,
                ["removedSoftBodyRefs"] = removedSoftBodyRefs,
                ["remainingVertices"] = pmx.Vertex.Count
            };
        }

        private object VertexGetWeights(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);

            var indices = args.GetIntArray("indices");
            if (indices == null && args.GetBool("selectedOnly", false))
            {
                indices = ctx.RunOnUi(() => ctx.Connector.View.PmxView.GetSelectedVertexIndices()) ?? new int[0];
            }

            if (indices != null)
            {
                var items = new List<object>(indices.Length);
                for (int i = 0; i < indices.Length; i++)
                {
                    int idx = indices[i];
                    ValidateRange(idx, pmx.Vertex.Count, "vertex");
                    items.Add(SerializeVertexWeights(pmx.Vertex[idx], idx, map));
                }
                return new Dictionary<string, object>
                {
                    ["count"] = items.Count,
                    ["items"] = items
                };
            }

            int single = args.RequireInt("index");
            ValidateRange(single, pmx.Vertex.Count, "vertex");
            return SerializeVertexWeights(pmx.Vertex[single], single, map);
        }

        private object VertexSetWeights(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var updated = new List<int>();

            var batch = args.GetArgsList("items");
            if (batch != null && batch.Count > 0)
            {
                for (int i = 0; i < batch.Count; i++)
                {
                    var item = batch[i];
                    int idx = item.RequireInt("index");
                    ValidateRange(idx, pmx.Vertex.Count, "vertex");
                    ApplyVertexWeights(pmx.Vertex[idx], map, item);
                    updated.Add(idx);
                }
            }
            else
            {
                var targetIndices = ResolveTargetVertexIndices(ctx, pmx, args, requiredIfEmpty: true);
                foreach (int idx in targetIndices)
                {
                    ValidateRange(idx, pmx.Vertex.Count, "vertex");
                    ApplyVertexWeights(pmx.Vertex[idx], map, args);
                    updated.Add(idx);
                }
            }

            var updatedArr = updated.ToArray();
            ctx.CommitPmx(
                pmx,
                PmxUpdateObject.Vertex,
                updatedArr.Length <= 5000 ? updatedArr : null,
                UpdateObject.Vertex,
                ModelRefreshKind.Weight);

            return new Dictionary<string, object>
            {
                ["updated"] = updatedArr.Length,
                ["indices"] = updatedArr
            };
        }

        private object VertexNormalizeWeights(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            float eps = args.GetFloat("epsilon", 1e-5f);
            IPXBone fallbackBone = args.Has("fallbackBone")
                ? map.ResolveBoneObj(args.GetRaw("fallbackBone"))
                : (pmx.Bone.Count > 0 ? pmx.Bone[0] : null);

            var targets = ResolveTargetVertexIndices(ctx, pmx, args, requiredIfEmpty: false);
            bool all = targets == null;
            int count = all ? pmx.Vertex.Count : targets.Count;
            int normalized = 0;
            int zeroFixed = 0;

            for (int t = 0; t < count; t++)
            {
                int idx = all ? t : targets[t];
                ValidateRange(idx, pmx.Vertex.Count, "vertex");
                var v = pmx.Vertex[idx];
                int res = NormalizeSingleVertexWeights(v, eps, fallbackBone);
                if (res == 1) normalized++;
                else if (res == 2) { normalized++; zeroFixed++; }
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.Vertex, null, UpdateObject.Vertex, ModelRefreshKind.Weight);

            return new Dictionary<string, object>
            {
                ["processed"] = count,
                ["normalized"] = normalized,
                ["zeroWeightFixed"] = zeroFixed
            };
        }

        private object VertexNormalizeSdef(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            bool convertInvalid = args.GetBool("convertInvalidToBdef2", true);
            bool recomputeC = args.GetBool("recomputeC", true);
            var targets = ResolveTargetVertexIndices(ctx, pmx, args, requiredIfEmpty: false);
            bool all = targets == null;
            int count = all ? pmx.Vertex.Count : targets.Count;

            int sdefCount = 0;
            int repaired = 0;
            int convertedToBdef2 = 0;

            for (int t = 0; t < count; t++)
            {
                int idx = all ? t : targets[t];
                ValidateRange(idx, pmx.Vertex.Count, "vertex");
                var v = pmx.Vertex[idx];
                if (!v.SDEF) continue;
                sdefCount++;

                if (v.Bone1 == null || v.Bone2 == null || ReferenceEquals(v.Bone1, v.Bone2))
                {
                    if (convertInvalid)
                    {
                        v.SDEF = false;
                        convertedToBdef2++;
                    }
                    continue;
                }

                // Enforce 2-bone normalized weights for SDEF
                v.Bone3 = null;
                v.Bone4 = null;
                v.Weight3 = 0f;
                v.Weight4 = 0f;
                float w1 = Math.Max(0f, SanitizeFinite(v.Weight1));
                float w2 = Math.Max(0f, SanitizeFinite(v.Weight2));
                float sum = w1 + w2;
                if (sum <= 1e-6f) { w1 = 0.5f; w2 = 0.5f; }
                else { w1 /= sum; w2 /= sum; }
                v.Weight1 = w1;
                v.Weight2 = w2;

                var p0 = v.Bone1.Position ?? new V3(0, 0, 0);
                var p1 = v.Bone2.Position ?? new V3(0, 0, 0);
                var vp = v.Position ?? new V3(0, 0, 0);

                // Project vertex onto bone line segment p0 -> p1 to compute SDEF_C
                float dx = p1.X - p0.X;
                float dy = p1.Y - p0.Y;
                float dz = p1.Z - p0.Z;
                float lenSq = dx * dx + dy * dy + dz * dz;

                bool cInvalid = v.SDEF_C == null || !IsFinite(v.SDEF_C) || (v.SDEF_C.LengthSq() < 1e-12f);
                V3 c;
                if (recomputeC || cInvalid)
                {
                    if (lenSq > 1e-10f)
                    {
                        float proj = ((vp.X - p0.X) * dx + (vp.Y - p0.Y) * dy + (vp.Z - p0.Z) * dz) / lenSq;
                        c = new V3(p0.X + dx * proj, p0.Y + dy * proj, p0.Z + dz * proj);
                    }
                    else
                    {
                        c = new V3(p0.X, p0.Y, p0.Z);
                    }
                    v.SDEF_C = c;
                }
                else
                {
                    c = v.SDEF_C;
                }

                bool r0Bad = v.SDEF_R0 == null || !IsFinite(v.SDEF_R0);
                bool r1Bad = v.SDEF_R1 == null || !IsFinite(v.SDEF_R1);
                bool rBothZero = !r0Bad && !r1Bad && v.SDEF_R0.LengthSq() < 1e-12f && v.SDEF_R1.LengthSq() < 1e-12f;
                if (r0Bad || r1Bad || rBothZero)
                {
                    v.SDEF_R0 = new V3((p0.X + c.X) * 0.5f, (p0.Y + c.Y) * 0.5f, (p0.Z + c.Z) * 0.5f);
                    v.SDEF_R1 = new V3((p1.X + c.X) * 0.5f, (p1.Y + c.Y) * 0.5f, (p1.Z + c.Z) * 0.5f);
                }

                repaired++;
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.Vertex, null, UpdateObject.Vertex, ModelRefreshKind.Weight);

            return new Dictionary<string, object>
            {
                ["sdefVertices"] = sdefCount,
                ["repaired"] = repaired,
                ["convertedToBdef2"] = convertedToBdef2
            };
        }

        private object VertexRepairNormals(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            bool recomputeAll = args.GetBool("recomputeAll", false);
            string mode = (args.GetString("mode", recomputeAll ? "recalculate_all" : "invalid_only") ?? "invalid_only").ToLowerInvariant();

            var targets = ResolveTargetVertexIndices(ctx, pmx, args, requiredIfEmpty: false);
            bool all = targets == null;
            int targetCount = all ? pmx.Vertex.Count : targets.Count;

            // Precompute area-weighted face normal sum per vertex
            var accumX = new double[pmx.Vertex.Count];
            var accumY = new double[pmx.Vertex.Count];
            var accumZ = new double[pmx.Vertex.Count];

            if (mode == "invalid_only" || mode == "recalculate_all")
            {
                for (int mi = 0; mi < pmx.Material.Count; mi++)
                {
                    var faces = pmx.Material[mi].Faces;
                    for (int fi = 0; fi < faces.Count; fi++)
                    {
                        var f = faces[fi];
                        if (f == null || f.Vertex1 == null || f.Vertex2 == null || f.Vertex3 == null) continue;
                        int i1 = map.IndexOf(f.Vertex1);
                        int i2 = map.IndexOf(f.Vertex2);
                        int i3 = map.IndexOf(f.Vertex3);
                        if (i1 < 0 || i2 < 0 || i3 < 0) continue;

                        var p1 = f.Vertex1.Position;
                        var p2 = f.Vertex2.Position;
                        var p3 = f.Vertex3.Position;
                        if (p1 == null || p2 == null || p3 == null) continue;

                        double e1x = p2.X - p1.X, e1y = p2.Y - p1.Y, e1z = p2.Z - p1.Z;
                        double e2x = p3.X - p1.X, e2y = p3.Y - p1.Y, e2z = p3.Z - p1.Z;
                        double nx = e1y * e2z - e1z * e2y;
                        double ny = e1z * e2x - e1x * e2z;
                        double nz = e1x * e2y - e1y * e2x;

                        if (double.IsNaN(nx) || double.IsInfinity(nx)) continue;
                        accumX[i1] += nx; accumY[i1] += ny; accumZ[i1] += nz;
                        accumX[i2] += nx; accumY[i2] += ny; accumZ[i2] += nz;
                        accumX[i3] += nx; accumY[i3] += ny; accumZ[i3] += nz;
                    }
                }
            }

            int updated = 0;
            for (int t = 0; t < targetCount; t++)
            {
                int idx = all ? t : targets[t];
                ValidateRange(idx, pmx.Vertex.Count, "vertex");
                var v = pmx.Vertex[idx];
                var n = v.Normal;
                bool valid = n != null && IsFinite(n) && n.LengthSq() > 1e-10f;

                if (mode == "flip")
                {
                    if (valid)
                    {
                        v.Normal = new V3(-n.X, -n.Y, -n.Z);
                        updated++;
                    }
                }
                else if (mode == "normalize_only")
                {
                    if (valid)
                    {
                        float len = (float)Math.Sqrt(n.X * n.X + n.Y * n.Y + n.Z * n.Z);
                        if (Math.Abs(len - 1f) > 1e-4f)
                        {
                            v.Normal = new V3(n.X / len, n.Y / len, n.Z / len);
                            updated++;
                        }
                    }
                }
                else if (mode == "recalculate_all" || !valid || Math.Abs(n.Length() - 1f) > 1e-3f)
                {
                    if (mode == "invalid_only" && valid)
                    {
                        float len = n.Length();
                        v.Normal = new V3(n.X / len, n.Y / len, n.Z / len);
                        updated++;
                    }
                    else
                    {
                        double ax = accumX[idx], ay = accumY[idx], az = accumZ[idx];
                        double alen = Math.Sqrt(ax * ax + ay * ay + az * az);
                        if (alen > 1e-12)
                            v.Normal = new V3((float)(ax / alen), (float)(ay / alen), (float)(az / alen));
                        else if (valid)
                        {
                            float len = n.Length();
                            v.Normal = new V3(n.X / len, n.Y / len, n.Z / len);
                        }
                        else
                            v.Normal = new V3(0f, 1f, 0f);
                        updated++;
                    }
                }
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.Vertex, null, UpdateObject.Vertex, ModelRefreshKind.Vertex);

            return new Dictionary<string, object>
            {
                ["processed"] = targetCount,
                ["updated"] = updated,
                ["mode"] = mode
            };
        }

        private object VertexMergeNear(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            float threshold = args.Has("threshold") ? args.GetFloat("threshold", 0.0001f) : args.GetFloat("distance", 0.0001f);
            if (threshold < 0f) throw new BridgeException("INVALID_PARAMS", "threshold must be >= 0.");
            bool sameMaterialOnly = args.GetBool("sameMaterialOnly", true);
            bool averagePosition = args.GetBool("averagePosition", true);
            bool removeDegenerate = args.GetBool("removeDegenerateFaces", true);

            var targets = ResolveTargetVertexIndices(ctx, pmx, args, requiredIfEmpty: false);
            int vc = pmx.Vertex.Count;
            var candidateIndices = new List<int>();
            if (targets == null)
            {
                for (int i = 0; i < vc; i++) candidateIndices.Add(i);
            }
            else
            {
                var seen = new HashSet<int>();
                for (int i = 0; i < targets.Count; i++)
                {
                    int idx = targets[i];
                    ValidateRange(idx, vc, "vertex");
                    if (seen.Add(idx)) candidateIndices.Add(idx);
                }
            }

            // Determine material ownership signature if sameMaterialOnly
            int[] vertexMat = null;
            if (sameMaterialOnly)
            {
                vertexMat = new int[vc];
                for (int i = 0; i < vc; i++) vertexMat[i] = -1;
                for (int mi = 0; mi < pmx.Material.Count; mi++)
                {
                    var faces = pmx.Material[mi].Faces;
                    for (int fi = 0; fi < faces.Count; fi++)
                    {
                        var f = faces[fi];
                        if (f == null) continue;
                        AssignVertexMat(vertexMat, map.IndexOf(f.Vertex1), mi);
                        AssignVertexMat(vertexMat, map.IndexOf(f.Vertex2), mi);
                        AssignVertexMat(vertexMat, map.IndexOf(f.Vertex3), mi);
                    }
                }
            }

            // Spatial hash grid for O(N) neighbor clustering
            double cellSize = Math.Max(threshold, 1e-6);
            double threshSq = (double)threshold * threshold;
            var grid = new Dictionary<CellKey, List<int>>();
            var parent = new int[vc];
            for (int i = 0; i < vc; i++) parent[i] = i;

            for (int c = 0; c < candidateIndices.Count; c++)
            {
                int vi = candidateIndices[c];
                var p = pmx.Vertex[vi].Position;
                if (p == null || !IsFinite(p)) continue;

                int gx = (int)Math.Floor(p.X / cellSize);
                int gy = (int)Math.Floor(p.Y / cellSize);
                int gz = (int)Math.Floor(p.Z / cellSize);

                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    var key = new CellKey(gx + dx, gy + dy, gz + dz);
                    if (!grid.TryGetValue(key, out List<int> bucket)) continue;
                    for (int b = 0; b < bucket.Count; b++)
                    {
                        int other = bucket[b];
                        if (sameMaterialOnly && vertexMat[vi] != vertexMat[other]) continue;
                        var op = pmx.Vertex[other].Position;
                        double ddx = p.X - op.X;
                        double ddy = p.Y - op.Y;
                        double ddz = p.Z - op.Z;
                        if (ddx * ddx + ddy * ddy + ddz * ddz <= threshSq)
                        {
                            Union(parent, other, vi);
                        }
                    }
                }

                var ownKey = new CellKey(gx, gy, gz);
                if (!grid.TryGetValue(ownKey, out List<int> ownBucket))
                {
                    ownBucket = new List<int>();
                    grid[ownKey] = ownBucket;
                }
                ownBucket.Add(vi);
            }

            // Collect clusters with size > 1
            var clusters = new Dictionary<int, List<int>>();
            for (int c = 0; c < candidateIndices.Count; c++)
            {
                int vi = candidateIndices[c];
                int root = Find(parent, vi);
                if (!clusters.TryGetValue(root, out List<int> members))
                {
                    members = new List<int>();
                    clusters[root] = members;
                }
                members.Add(vi);
            }

            var remap = new Dictionary<IPXVertex, IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
            var toRemove = new HashSet<IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
            int mergedGroups = 0;

            foreach (var kv in clusters)
            {
                var members = kv.Value;
                if (members.Count <= 1) continue;
                mergedGroups++;
                members.Sort();
                var rep = pmx.Vertex[members[0]];

                if (averagePosition)
                {
                    double px = 0, py = 0, pz = 0, nx = 0, ny = 0, nz = 0;
                    for (int i = 0; i < members.Count; i++)
                    {
                        var mv = pmx.Vertex[members[i]];
                        px += mv.Position.X; py += mv.Position.Y; pz += mv.Position.Z;
                        if (mv.Normal != null && IsFinite(mv.Normal))
                        {
                            nx += mv.Normal.X; ny += mv.Normal.Y; nz += mv.Normal.Z;
                        }
                    }
                    rep.Position = new V3((float)(px / members.Count), (float)(py / members.Count), (float)(pz / members.Count));
                    double nlen = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    if (nlen > 1e-12)
                        rep.Normal = new V3((float)(nx / nlen), (float)(ny / nlen), (float)(nz / nlen));
                }

                for (int i = 1; i < members.Count; i++)
                {
                    var mv = pmx.Vertex[members[i]];
                    remap[mv] = rep;
                    toRemove.Add(mv);
                }
            }

            if (toRemove.Count == 0)
            {
                return new Dictionary<string, object>
                {
                    ["mergedGroups"] = 0,
                    ["removedVertices"] = 0,
                    ["removedDegenerateFaces"] = 0,
                    ["remainingVertices"] = pmx.Vertex.Count
                };
            }

            // Remap faces and optionally drop degenerate faces
            int removedDegen = 0;
            for (int mi = 0; mi < pmx.Material.Count; mi++)
            {
                var faces = pmx.Material[mi].Faces;
                for (int fi = faces.Count - 1; fi >= 0; fi--)
                {
                    var f = faces[fi];
                    if (f == null) continue;
                    if (f.Vertex1 != null && remap.TryGetValue(f.Vertex1, out IPXVertex r1)) f.Vertex1 = r1;
                    if (f.Vertex2 != null && remap.TryGetValue(f.Vertex2, out IPXVertex r2)) f.Vertex2 = r2;
                    if (f.Vertex3 != null && remap.TryGetValue(f.Vertex3, out IPXVertex r3)) f.Vertex3 = r3;
                    if (removeDegenerate &&
                        (ReferenceEquals(f.Vertex1, f.Vertex2) ||
                         ReferenceEquals(f.Vertex2, f.Vertex3) ||
                         ReferenceEquals(f.Vertex3, f.Vertex1)))
                    {
                        faces.RemoveAt(fi);
                        removedDegen++;
                    }
                }
            }

            // Remap morph offsets (deduplicate per morph)
            for (int mi = 0; mi < pmx.Morph.Count; mi++)
            {
                var m = pmx.Morph[mi];
                if (m.IsVertex)
                {
                    var seenV = new HashSet<IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
                    for (int oi = 0; oi < m.Offsets.Count; oi++)
                    {
                        var off = m.Offsets[oi] as IPXVertexMorphOffset;
                        if (off == null || off.Vertex == null) continue;
                        if (remap.TryGetValue(off.Vertex, out IPXVertex rv))
                            off.Vertex = rv;
                    }
                    for (int oi = m.Offsets.Count - 1; oi >= 0; oi--)
                    {
                        var off = m.Offsets[oi] as IPXVertexMorphOffset;
                        if (off == null || off.Vertex == null) continue;
                        if (!seenV.Add(off.Vertex))
                            m.Offsets.RemoveAt(oi);
                    }
                }
                else if (m.IsUV)
                {
                    var seenV = new HashSet<IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
                    for (int oi = 0; oi < m.Offsets.Count; oi++)
                    {
                        var off = m.Offsets[oi] as IPXUVMorphOffset;
                        if (off == null || off.Vertex == null) continue;
                        if (remap.TryGetValue(off.Vertex, out IPXVertex rv))
                            off.Vertex = rv;
                    }
                    for (int oi = m.Offsets.Count - 1; oi >= 0; oi--)
                    {
                        var off = m.Offsets[oi] as IPXUVMorphOffset;
                        if (off == null || off.Vertex == null) continue;
                        if (!seenV.Add(off.Vertex))
                            m.Offsets.RemoveAt(oi);
                    }
                }
            }

            // Remap softbody anchors and pins
            for (int si = 0; si < pmx.SoftBody.Count; si++)
            {
                var sb = pmx.SoftBody[si];
                for (int ai = 0; ai < sb.Anchors.Count; ai++)
                {
                    var a = sb.Anchors[ai];
                    if (a != null && a.Vertex != null && remap.TryGetValue(a.Vertex, out IPXVertex rv))
                        a.Vertex = rv;
                }
                var seenPin = new HashSet<IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
                for (int pi = 0; pi < sb.Pins.Count; pi++)
                {
                    var pv = sb.Pins[pi];
                    if (pv != null && remap.TryGetValue(pv, out IPXVertex rv))
                        sb.Pins[pi] = rv;
                }
                for (int pi = sb.Pins.Count - 1; pi >= 0; pi--)
                {
                    var pv = sb.Pins[pi];
                    if (pv == null || !seenPin.Add(pv))
                        sb.Pins.RemoveAt(pi);
                }
            }

            // Remove merged vertices
            for (int vi = pmx.Vertex.Count - 1; vi >= 0; vi--)
            {
                if (toRemove.Contains(pmx.Vertex[vi]))
                    pmx.Vertex.RemoveAt(vi);
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["mergedGroups"] = mergedGroups,
                ["removedVertices"] = toRemove.Count,
                ["removedDegenerateFaces"] = removedDegen,
                ["remainingVertices"] = pmx.Vertex.Count
            };
        }

        private object VertexSplitShared(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            bool byMaterial = args.GetBool("byMaterial", true);
            string mode = (args.GetString("mode", byMaterial ? "by_material" : "by_face") ?? "by_material").ToLowerInvariant();
            if (mode == "by_face") byMaterial = false;
            else if (mode == "by_material") byMaterial = true;

            var targets = ResolveTargetVertexIndices(ctx, pmx, args, requiredIfEmpty: false);
            HashSet<IPXVertex> allowed = null;
            if (targets != null)
            {
                allowed = new HashSet<IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
                for (int i = 0; i < targets.Count; i++)
                {
                    ValidateRange(targets[i], pmx.Vertex.Count, "vertex");
                    allowed.Add(pmx.Vertex[targets[i]]);
                }
            }

            var cloneMap = new Dictionary<IPXVertex, List<IPXVertex>>(ReferenceEqualityComparer<IPXVertex>.Instance);
            int createdVertices = 0;

            if (byMaterial)
            {
                // First material that uses a vertex keeps original; subsequent materials get a per-material clone
                var firstMatOwner = new Dictionary<IPXVertex, int>(ReferenceEqualityComparer<IPXVertex>.Instance);
                for (int mi = 0; mi < pmx.Material.Count; mi++)
                {
                    var matClones = new Dictionary<IPXVertex, IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
                    var faces = pmx.Material[mi].Faces;
                    for (int fi = 0; fi < faces.Count; fi++)
                    {
                        var f = faces[fi];
                        if (f == null) continue;
                        f.Vertex1 = SplitVertexForMaterial(ctx, pmx, f.Vertex1, mi, allowed, firstMatOwner, matClones, cloneMap, ref createdVertices);
                        f.Vertex2 = SplitVertexForMaterial(ctx, pmx, f.Vertex2, mi, allowed, firstMatOwner, matClones, cloneMap, ref createdVertices);
                        f.Vertex3 = SplitVertexForMaterial(ctx, pmx, f.Vertex3, mi, allowed, firstMatOwner, matClones, cloneMap, ref createdVertices);
                    }
                }
            }
            else
            {
                // Split per face: first face keeps original, each subsequent face gets a clone
                var used = new HashSet<IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
                for (int mi = 0; mi < pmx.Material.Count; mi++)
                {
                    var faces = pmx.Material[mi].Faces;
                    for (int fi = 0; fi < faces.Count; fi++)
                    {
                        var f = faces[fi];
                        if (f == null) continue;
                        f.Vertex1 = SplitVertexForFace(ctx, pmx, f.Vertex1, allowed, used, cloneMap, ref createdVertices);
                        f.Vertex2 = SplitVertexForFace(ctx, pmx, f.Vertex2, allowed, used, cloneMap, ref createdVertices);
                        f.Vertex3 = SplitVertexForFace(ctx, pmx, f.Vertex3, allowed, used, cloneMap, ref createdVertices);
                    }
                }
            }

            int duplicatedMorphOffsets = 0;
            if (cloneMap.Count > 0)
            {
                duplicatedMorphOffsets = DuplicateMorphOffsetsForClones(ctx, pmx, cloneMap);
                ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);
            }

            return new Dictionary<string, object>
            {
                ["splitSourceVertices"] = cloneMap.Count,
                ["createdVertices"] = createdVertices,
                ["duplicatedMorphOffsets"] = duplicatedMorphOffsets,
                ["totalVertices"] = pmx.Vertex.Count
            };
        }

        // =====================================================================
        // DOMAIN: face
        // =====================================================================

        private object HandleFace(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "list": return FaceList(ctx, args);
                case "get": return FaceGet(ctx, args);
                case "create": return FaceCreate(ctx, args);
                case "delete": return FaceDelete(ctx, args);
                case "reverse": return FaceReverse(ctx, args);
                case "reassign_material": return FaceReassignMaterial(ctx, args);
                case "delete_degenerate": return FaceDeleteDegenerate(ctx, args);
                case "delete_duplicate": return FaceDeleteDuplicate(ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'face." + action + "'.");
            }
        }

        private object FaceList(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            string detail = ctx.Fold.Detail;

            bool hasMaterial = args.Has("material");
            bool hasVertex = args.Has("vertex");
            bool selectedOnly = args.GetBool("selectedOnly", false);

            int? filterMat = hasMaterial ? (int?)map.ResolveMaterial(args.GetRaw("material")) : null;
            int? filterVert = hasVertex ? args.GetNullableInt("vertex") : null;
            HashSet<int> selectedSet = null;
            if (selectedOnly)
            {
                var sel = ctx.RunOnUi(() => ctx.Connector.View.PmxView.GetSelectedFaceIndices()) ?? new int[0];
                selectedSet = new HashSet<int>(sel);
            }

            var filtered = new List<KeyValuePair<int, IPXFace>>();
            int startMat = filterMat.HasValue ? filterMat.Value : 0;
            int endMat = filterMat.HasValue ? filterMat.Value + 1 : pmx.Material.Count;

            for (int mi = startMat; mi < endMat; mi++)
            {
                var faces = pmx.Material[mi].Faces;
                int baseGlobal = map.MaterialFaceStart[mi];
                for (int fi = 0; fi < faces.Count; fi++)
                {
                    int globalIdx = baseGlobal + fi;
                    if (selectedSet != null && !selectedSet.Contains(globalIdx)) continue;
                    var f = faces[fi];
                    if (filterVert.HasValue)
                    {
                        int tv = filterVert.Value;
                        if (map.IndexOf(f.Vertex1) != tv && map.IndexOf(f.Vertex2) != tv && map.IndexOf(f.Vertex3) != tv)
                            continue;
                    }
                    filtered.Add(new KeyValuePair<int, IPXFace>(globalIdx, f));
                }
            }

            return ResponseShaper.PaginateIndexed(
                filtered,
                ctx.Fold,
                (f, globalIdx) =>
                {
                    map.TryResolveGlobalFaceIndex(globalIdx, out int mi, out int localIdx);
                    return SerializeFace(f, globalIdx, mi, localIdx, pmx, map, detail);
                },
                "face");
        }

        private object FaceGet(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            string detail = args.Has("detail") ? ctx.Fold.Detail : "full";

            int mi, localIdx, globalIdx;
            if (args.Has("material"))
            {
                mi = map.ResolveMaterial(args.GetRaw("material"));
                localIdx = args.Has("localIndex") ? args.RequireInt("localIndex") : args.RequireInt("index");
                ValidateRange(localIdx, pmx.Material[mi].Faces.Count, "face (local)");
                globalIdx = map.MaterialFaceStart[mi] + localIdx;
            }
            else
            {
                globalIdx = args.RequireInt("index");
                if (!map.TryResolveGlobalFaceIndex(globalIdx, out mi, out localIdx))
                    throw new BridgeException("OUT_OF_RANGE", "Face index " + globalIdx + " out of range [0.." + (map.TotalFaceCount - 1) + "].");
            }

            var row = SerializeFace(pmx.Material[mi].Faces[localIdx], globalIdx, mi, localIdx, pmx, map, detail);
            if (ctx.Fold.Fields != null && ctx.Fold.Fields.Length > 0)
                row = ResponseShaper.Project(row, ctx.Fold.Fields);
            return row;
        }

        private object FaceCreate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            if (pmx.Material.Count == 0)
                throw new BridgeException("INVALID_STATE", "Model has no materials. Create a material before adding faces.");

            int defaultMatIdx = args.Has("material") ? map.ResolveMaterial(args.GetRaw("material")) : 0;
            var addedGlobal = new List<int>();
            int created = 0;

            var items = args.GetArgsList("items");
            if (items != null && items.Count > 0)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    int mi = item.Has("material") ? map.ResolveMaterial(item.GetRaw("material")) : defaultMatIdx;
                    var verts = ParseFaceTriple(item);
                    AddFaceToMaterial(ctx, pmx, mi, verts[0], verts[1], verts[2]);
                    created++;
                }
            }
            else if (args.Has("faces"))
            {
                var facesList = args.GetList("faces");
                if (facesList == null || facesList.Count == 0)
                    throw new BridgeException("INVALID_PARAMS", "Parameter 'faces' must be a non-empty array of [v1, v2, v3].");

                for (int i = 0; i < facesList.Count; i++)
                {
                    var tuple = ParseTripleRaw(facesList[i]);
                    AddFaceToMaterial(ctx, pmx, defaultMatIdx, tuple[0], tuple[1], tuple[2]);
                    created++;
                }
            }
            else
            {
                var verts = ParseFaceTriple(args);
                AddFaceToMaterial(ctx, pmx, defaultMatIdx, verts[0], verts[1], verts[2]);
                created++;
            }

            var newMap = PmxIndexMap.Build(pmx);
            int baseStart = newMap.MaterialFaceStart[defaultMatIdx] + newMap.MaterialFaceCount[defaultMatIdx] - created;
            for (int i = 0; i < created; i++)
                addedGlobal.Add(Math.Max(0, baseStart + i));

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["created"] = created,
                ["materialIndex"] = defaultMatIdx,
                ["globalIndices"] = addedGlobal.ToArray(),
                ["totalFaces"] = newMap.TotalFaceCount
            };
        }

        private object FaceDelete(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            bool deleteOrphans = args.GetBool("deleteOrphanVertices", false);

            var perMatRemovals = new Dictionary<int, HashSet<int>>();
            if (args.Has("material"))
            {
                int mi = map.ResolveMaterial(args.GetRaw("material"));
                var localArr = args.GetIntArray("localIndices") ?? args.GetIntArray("indices");
                if (localArr == null && args.Has("index"))
                    localArr = new[] { args.RequireInt("index") };
                if (localArr == null || localArr.Length == 0)
                    throw new BridgeException("INVALID_PARAMS", "Provide 'indices' or 'index' to delete.");

                var set = new HashSet<int>();
                for (int i = 0; i < localArr.Length; i++)
                {
                    ValidateRange(localArr[i], pmx.Material[mi].Faces.Count, "face (local)");
                    set.Add(localArr[i]);
                }
                perMatRemovals[mi] = set;
            }
            else
            {
                int[] globals = args.GetIntArray("indices");
                if (globals == null && args.Has("index"))
                    globals = new[] { args.RequireInt("index") };
                if (globals == null && args.GetBool("selectedOnly", false))
                    globals = ctx.RunOnUi(() => ctx.Connector.View.PmxView.GetSelectedFaceIndices()) ?? new int[0];
                if (globals == null)
                    throw new BridgeException("INVALID_PARAMS", "Provide 'indices', 'index', or 'selectedOnly: true'.");

                for (int i = 0; i < globals.Length; i++)
                {
                    if (!map.TryResolveGlobalFaceIndex(globals[i], out int mi, out int li))
                        throw new BridgeException("OUT_OF_RANGE", "Face index " + globals[i] + " out of range.");
                    if (!perMatRemovals.TryGetValue(mi, out HashSet<int> set))
                    {
                        set = new HashSet<int>();
                        perMatRemovals[mi] = set;
                    }
                    set.Add(li);
                }
            }

            int deletedFaces = 0;
            foreach (var kv in perMatRemovals)
            {
                var faces = pmx.Material[kv.Key].Faces;
                var list = new List<int>(kv.Value);
                list.Sort();
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    faces.RemoveAt(list[i]);
                    deletedFaces++;
                }
            }

            int removedOrphans = 0;
            if (deleteOrphans && deletedFaces > 0)
            {
                removedOrphans = DeleteUnreferencedVertices(pmx);
            }

            if (deletedFaces > 0)
                ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            var afterMap = PmxIndexMap.Build(pmx);
            return new Dictionary<string, object>
            {
                ["deletedFaces"] = deletedFaces,
                ["deletedOrphanVertices"] = removedOrphans,
                ["remainingFaces"] = afterMap.TotalFaceCount
            };
        }

        private object FaceReverse(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            bool flipNormals = args.Has("flipVertexNormals")
                ? args.GetBool("flipVertexNormals", false)
                : args.GetBool("flipNormals", false);

            var targetFaces = CollectTargetFaces(ctx, pmx, map, args);
            var touchedVerts = new HashSet<IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);

            for (int i = 0; i < targetFaces.Count; i++)
            {
                var f = targetFaces[i];
                if (f == null) continue;
                var tmp = f.Vertex2;
                f.Vertex2 = f.Vertex3;
                f.Vertex3 = tmp;

                if (flipNormals)
                {
                    if (f.Vertex1 != null) touchedVerts.Add(f.Vertex1);
                    if (f.Vertex2 != null) touchedVerts.Add(f.Vertex2);
                    if (f.Vertex3 != null) touchedVerts.Add(f.Vertex3);
                }
            }

            if (flipNormals)
            {
                foreach (var v in touchedVerts)
                {
                    if (v.Normal != null)
                        v.Normal = new V3(-v.Normal.X, -v.Normal.Y, -v.Normal.Z);
                }
            }

            if (targetFaces.Count > 0)
                ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Face, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["reversedFaces"] = targetFaces.Count,
                ["flippedVertexNormals"] = flipNormals ? touchedVerts.Count : 0
            };
        }

        private object FaceReassignMaterial(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            object targetKey = args.Has("targetMaterial") ? args.GetRaw("targetMaterial") : args.GetRaw("material");
            if (targetKey == null)
                throw new BridgeException("INVALID_PARAMS", "Missing required parameter 'targetMaterial'.");
            int targetMatIdx = map.ResolveMaterial(targetKey);
            var targetMat = pmx.Material[targetMatIdx];

            int moved = 0;
            if (args.Has("fromMaterial"))
            {
                int srcIdx = map.ResolveMaterial(args.GetRaw("fromMaterial"));
                if (srcIdx != targetMatIdx)
                {
                    var srcFaces = pmx.Material[srcIdx].Faces;
                    for (int i = 0; i < srcFaces.Count; i++)
                        targetMat.Faces.Add(srcFaces[i]);
                    moved = srcFaces.Count;
                    srcFaces.Clear();
                }
            }
            else
            {
                var globals = args.GetIntArray("indices");
                if (globals == null && args.GetBool("selectedOnly", false))
                    globals = ctx.RunOnUi(() => ctx.Connector.View.PmxView.GetSelectedFaceIndices()) ?? new int[0];
                if (globals == null || globals.Length == 0)
                    throw new BridgeException("INVALID_PARAMS", "Provide 'indices', 'fromMaterial', or 'selectedOnly: true'.");

                var perMat = new Dictionary<int, List<int>>();
                var seen = new HashSet<int>();
                for (int i = 0; i < globals.Length; i++)
                {
                    int g = globals[i];
                    if (!seen.Add(g)) continue;
                    if (!map.TryResolveGlobalFaceIndex(g, out int mi, out int li))
                        throw new BridgeException("OUT_OF_RANGE", "Face index " + g + " out of range.");
                    if (mi == targetMatIdx) continue;
                    if (!perMat.TryGetValue(mi, out List<int> list))
                    {
                        list = new List<int>();
                        perMat[mi] = list;
                    }
                    list.Add(li);
                }

                // Append in ascending order, then remove in descending order per material
                foreach (var kv in perMat)
                {
                    var srcFaces = pmx.Material[kv.Key].Faces;
                    var list = kv.Value;
                    list.Sort();
                    for (int i = 0; i < list.Count; i++)
                    {
                        targetMat.Faces.Add(srcFaces[list[i]]);
                        moved++;
                    }
                    for (int i = list.Count - 1; i >= 0; i--)
                        srcFaces.RemoveAt(list[i]);
                }
            }

            if (moved > 0)
                ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["movedFaces"] = moved,
                ["targetMaterialIndex"] = targetMatIdx,
                ["targetMaterialName"] = targetMat.Name,
                ["targetMaterialFaceCount"] = targetMat.Faces.Count
            };
        }

        private object FaceDeleteDegenerate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);

            // Unified degenerate-face threshold (matches QueryHandlers & offline TS queryEngine):
            // double-precision triangle area 0.5 * |cross| <= 1e-10 (exact zero / collinear faces only).
            const double DefaultDegenerateAreaEpsilon = 1e-10;
            double areaEps = args.Has("areaEpsilon")
                ? args.GetDouble("areaEpsilon", DefaultDegenerateAreaEpsilon)
                : (args.Has("areaThreshold")
                    ? args.GetDouble("areaThreshold", DefaultDegenerateAreaEpsilon)
                    : args.GetDouble("epsilon", DefaultDegenerateAreaEpsilon));
            bool checkNull = args.GetBool("checkNullVertices", true);
            bool checkDup = args.GetBool("checkDuplicateVertices", true);
            bool checkArea = args.GetBool("checkZeroArea", true);

            int startMat = 0, endMat = pmx.Material.Count;
            if (args.Has("material"))
            {
                startMat = map.ResolveMaterial(args.GetRaw("material"));
                endMat = startMat + 1;
            }

            int removed = 0;
            for (int mi = startMat; mi < endMat; mi++)
            {
                var faces = pmx.Material[mi].Faces;
                for (int fi = faces.Count - 1; fi >= 0; fi--)
                {
                    var f = faces[fi];
                    bool bad = false;
                    if (f == null)
                    {
                        bad = true;
                    }
                    else
                    {
                        int i1 = map.IndexOf(f.Vertex1);
                        int i2 = map.IndexOf(f.Vertex2);
                        int i3 = map.IndexOf(f.Vertex3);
                        if (checkNull && (i1 < 0 || i2 < 0 || i3 < 0))
                            bad = true;
                        else if (checkDup && (i1 == i2 || i2 == i3 || i3 == i1))
                            bad = true;
                        else if (checkArea && f.Vertex1 != null && f.Vertex2 != null && f.Vertex3 != null)
                        {
                            double area = ComputeFaceArea(f.Vertex1.Position, f.Vertex2.Position, f.Vertex3.Position);
                            if (double.IsNaN(area) || double.IsInfinity(area) || area <= areaEps)
                                bad = true;
                        }
                    }

                    if (bad)
                    {
                        faces.RemoveAt(fi);
                        removed++;
                    }
                }
            }

            if (removed > 0)
                ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            var afterMap = PmxIndexMap.Build(pmx);
            return new Dictionary<string, object>
            {
                ["removed"] = removed,
                ["remainingFaces"] = afterMap.TotalFaceCount
            };
        }

        private object FaceDeleteDuplicate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            bool ignoreWinding = args.GetBool("ignoreWinding", false);
            bool sameMaterialOnly = args.GetBool("sameMaterialOnly", true);

            int startMat = 0, endMat = pmx.Material.Count;
            if (args.Has("material"))
            {
                startMat = map.ResolveMaterial(args.GetRaw("material"));
                endMat = startMat + 1;
            }

            int removed = 0;
            HashSet<FaceKey> globalSeen = sameMaterialOnly ? null : new HashSet<FaceKey>();

            for (int mi = startMat; mi < endMat; mi++)
            {
                var seen = sameMaterialOnly ? new HashSet<FaceKey>() : globalSeen;
                var faces = pmx.Material[mi].Faces;
                var toKeep = new List<IPXFace>(faces.Count);
                for (int fi = 0; fi < faces.Count; fi++)
                {
                    var f = faces[fi];
                    if (f == null) { removed++; continue; }
                    int a = map.IndexOf(f.Vertex1);
                    int b = map.IndexOf(f.Vertex2);
                    int c = map.IndexOf(f.Vertex3);
                    var key = MakeFaceKey(a, b, c, ignoreWinding);
                    if (seen.Add(key))
                        toKeep.Add(f);
                    else
                        removed++;
                }

                if (toKeep.Count != faces.Count)
                {
                    faces.Clear();
                    for (int i = 0; i < toKeep.Count; i++)
                        faces.Add(toKeep[i]);
                }
            }

            if (removed > 0)
                ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            var afterMap = PmxIndexMap.Build(pmx);
            return new Dictionary<string, object>
            {
                ["removed"] = removed,
                ["remainingFaces"] = afterMap.TotalFaceCount
            };
        }

        // =====================================================================
        // DOMAIN: material
        // =====================================================================

        private object HandleMaterial(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "list": return MaterialList(ctx, args);
                case "get": return MaterialGet(ctx, args);
                case "create": return MaterialCreate(ctx, args);
                case "update": return MaterialUpdate(ctx, args);
                case "delete": return MaterialDelete(ctx, args);
                case "reorder": return MaterialReorder(ctx, args);
                case "merge": return MaterialMerge(ctx, args);
                case "merge_same": return MaterialMergeSame(ctx, args);
                case "duplicate_parts": return MaterialDuplicateParts(ctx, args);
                case "split_by_selection": return MaterialSplitBySelection(ctx, args);
                case "set_textures": return MaterialSetTextures(ctx, args);
                case "set_both_sided": return MaterialSetBothSided(ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'material." + action + "'.");
            }
        }

        private object MaterialList(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            string detail = ctx.Fold.Detail;

            string filter = args.GetString("filter", null);
            bool? bothDraw = args.GetNullableBool("bothDraw");
            bool? hasTexture = args.GetNullableBool("hasTexture");

            if (string.IsNullOrEmpty(filter) && !bothDraw.HasValue && !hasTexture.HasValue)
            {
                return ResponseShaper.Paginate(
                    pmx.Material,
                    ctx.Fold,
                    (m, idx) => SerializeMaterial(m, idx, map, detail),
                    "material");
            }

            var filtered = new List<KeyValuePair<int, IPXMaterial>>();
            for (int i = 0; i < pmx.Material.Count; i++)
            {
                var m = pmx.Material[i];
                if (!string.IsNullOrEmpty(filter))
                {
                    bool match = (m.Name != null && m.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                 (m.NameE != null && m.NameE.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!match) continue;
                }
                if (bothDraw.HasValue && m.BothDraw != bothDraw.Value) continue;
                if (hasTexture.HasValue && (!string.IsNullOrEmpty(m.Tex)) != hasTexture.Value) continue;
                filtered.Add(new KeyValuePair<int, IPXMaterial>(i, m));
            }

            return ResponseShaper.PaginateIndexed(
                filtered,
                ctx.Fold,
                (m, idx) => SerializeMaterial(m, idx, map, detail),
                "material");
        }

        private object MaterialGet(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveMaterialArg(map, args);
            string detail = args.Has("detail") ? ctx.Fold.Detail : "full";
            var row = SerializeMaterial(pmx.Material[idx], idx, map, detail);
            if (ctx.Fold.Fields != null && ctx.Fold.Fields.Length > 0)
                row = ResponseShaper.Project(row, ctx.Fold.Fields);
            return row;
        }

        private object MaterialCreate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var mat = ctx.Builder.Material();

            // Sensible MMD defaults
            mat.Name = args.GetString("name", "Material_" + pmx.Material.Count);
            mat.NameE = args.GetString("nameE", "");
            mat.Diffuse = new V4(1f, 1f, 1f, 1f);
            mat.Specular = new V3(0f, 0f, 0f);
            mat.Power = 5f;
            mat.Ambient = new V3(0.5f, 0.5f, 0.5f);
            mat.BothDraw = false;
            mat.Shadow = true;
            mat.SelfShadowMap = true;
            mat.SelfShadow = true;
            mat.VertexColor = false;
            mat.PrimitiveType = PrimitiveType.Tri;
            mat.Edge = true;
            mat.EdgeColor = new V4(0f, 0f, 0f, 1f);
            mat.EdgeSize = 1f;
            mat.Tex = "";
            mat.Sphere = "";
            mat.SphereMode = SphereType.None;
            mat.Toon = "";
            mat.Memo = "";

            ApplyMaterialProps(mat, args);

            int idx;
            int? insertAt = args.GetNullableInt("insertAt");
            if (insertAt.HasValue && insertAt.Value >= 0 && insertAt.Value <= pmx.Material.Count)
            {
                pmx.Material.Insert(insertAt.Value, mat);
                idx = insertAt.Value;
            }
            else
            {
                pmx.Material.Add(mat);
                idx = pmx.Material.Count - 1;
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Material, ModelRefreshKind.All);

            var map = PmxIndexMap.Build(pmx);
            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["material"] = SerializeMaterial(mat, idx, map, "standard"),
                ["totalMaterials"] = pmx.Material.Count
            };
        }

        private object MaterialUpdate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var updatedIndices = ResolveMaterialIndicesArg(map, args, allowAllFallback: false);

            for (int i = 0; i < updatedIndices.Length; i++)
                ApplyMaterialProps(pmx.Material[updatedIndices[i]], args);

            ctx.CommitPmx(pmx, PmxUpdateObject.Material, updatedIndices, UpdateObject.Material, ModelRefreshKind.Material);

            return new Dictionary<string, object>
            {
                ["updated"] = updatedIndices.Length,
                ["indices"] = updatedIndices,
                ["material"] = updatedIndices.Length == 1
                    ? SerializeMaterial(pmx.Material[updatedIndices[0]], updatedIndices[0], map, "standard")
                    : null
            };
        }

        private object MaterialDelete(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var targetIndices = ResolveMaterialIndicesArg(map, args, allowAllFallback: false);
            bool deleteOrphans = args.GetBool("deleteOrphanVertices", true);
            bool deleteFaces = args.GetBool("deleteFaces", true);

            IPXMaterial reassignTarget = null;
            if (args.Has("reassignTo"))
            {
                reassignTarget = map.ResolveMaterialObj(args.GetRaw("reassignTo"));
                deleteFaces = false;
            }

            var toDelete = new HashSet<IPXMaterial>(ReferenceEqualityComparer<IPXMaterial>.Instance);
            var sorted = new List<int>(targetIndices);
            sorted.Sort();
            for (int i = 0; i < sorted.Count; i++)
                toDelete.Add(pmx.Material[sorted[i]]);

            if (reassignTarget != null && toDelete.Contains(reassignTarget))
                throw new BridgeException("INVALID_PARAMS", "reassignTo material cannot be one of the materials being deleted.");

            int movedFaces = 0;
            int removedFaces = 0;
            for (int i = 0; i < sorted.Count; i++)
            {
                var mat = pmx.Material[sorted[i]];
                if (!deleteFaces && reassignTarget != null)
                {
                    for (int fi = 0; fi < mat.Faces.Count; fi++)
                        reassignTarget.Faces.Add(mat.Faces[fi]);
                    movedFaces += mat.Faces.Count;
                    mat.Faces.Clear();
                }
                else
                {
                    removedFaces += mat.Faces.Count;
                }
            }

            // Clean up material morph offsets & softbody material refs
            int removedMorphOffsets = 0;
            for (int mi = 0; mi < pmx.Morph.Count; mi++)
            {
                var m = pmx.Morph[mi];
                if (!m.IsMaterial) continue;
                for (int oi = m.Offsets.Count - 1; oi >= 0; oi--)
                {
                    var off = m.Offsets[oi] as IPXMaterialMorphOffset;
                    if (off != null && off.Material != null && toDelete.Contains(off.Material))
                    {
                        m.Offsets.RemoveAt(oi);
                        removedMorphOffsets++;
                    }
                }
            }

            int clearedSoftBodies = 0;
            for (int si = 0; si < pmx.SoftBody.Count; si++)
            {
                var sb = pmx.SoftBody[si];
                if (sb.Material != null && toDelete.Contains(sb.Material))
                {
                    sb.Material = reassignTarget;
                    clearedSoftBodies++;
                }
            }

            // Remove materials in descending order
            for (int i = sorted.Count - 1; i >= 0; i--)
                pmx.Material.RemoveAt(sorted[i]);

            int removedOrphans = 0;
            if (deleteOrphans && removedFaces > 0)
                removedOrphans = DeleteUnreferencedVertices(pmx);

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["deletedMaterials"] = sorted.Count,
                ["removedFaces"] = removedFaces,
                ["movedFaces"] = movedFaces,
                ["deletedOrphanVertices"] = removedOrphans,
                ["removedMorphOffsets"] = removedMorphOffsets,
                ["updatedSoftBodies"] = clearedSoftBodies,
                ["remainingMaterials"] = pmx.Material.Count
            };
        }

        private object MaterialReorder(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int count = pmx.Material.Count;

            if (args.Has("order"))
            {
                var order = args.GetIntArray("order");
                ReorderListByPermutation(pmx.Material, order, "material");
            }
            else
            {
                int fromIdx = args.Has("from")
                    ? map.ResolveMaterial(args.GetRaw("from"))
                    : ResolveMaterialArg(map, args);
                int toIdx = args.Has("toIndex")
                    ? args.RequireInt("toIndex")
                    : (args.Has("to") ? args.RequireInt("to") : args.RequireInt("targetIndex"));
                MoveListItem(pmx.Material, fromIdx, toIdx, "material");
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Material, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["reordered"] = true,
                ["totalMaterials"] = count
            };
        }

        private object MaterialMerge(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);

            var rawList = args.GetList("materials") ?? args.GetList("indices");
            if (rawList == null || rawList.Count < 2)
                throw new BridgeException("INVALID_PARAMS", "Provide 'materials' with at least 2 material indices or names to merge.");

            var sourceIndices = new List<int>();
            var seen = new HashSet<int>();
            for (int i = 0; i < rawList.Count; i++)
            {
                int idx = map.ResolveMaterial(rawList[i]);
                if (seen.Add(idx)) sourceIndices.Add(idx);
            }
            if (sourceIndices.Count < 2)
                throw new BridgeException("INVALID_PARAMS", "At least 2 distinct materials are required to merge.");

            int targetIdx = args.Has("target")
                ? map.ResolveMaterial(args.GetRaw("target"))
                : (args.Has("targetIndex") ? map.ResolveMaterial(args.GetRaw("targetIndex")) : sourceIndices[0]);
            var targetMat = pmx.Material[targetIdx];

            if (args.Has("name"))
                targetMat.Name = args.GetString("name", targetMat.Name);

            var absorbed = new HashSet<IPXMaterial>(ReferenceEqualityComparer<IPXMaterial>.Instance);
            int movedFaces = 0;
            for (int i = 0; i < sourceIndices.Count; i++)
            {
                int si = sourceIndices[i];
                if (si == targetIdx) continue;
                var src = pmx.Material[si];
                absorbed.Add(src);
                for (int fi = 0; fi < src.Faces.Count; fi++)
                    targetMat.Faces.Add(src.Faces[fi]);
                movedFaces += src.Faces.Count;
                src.Faces.Clear();
            }

            RemapMergedMaterials(pmx, absorbed, targetMat);

            for (int i = pmx.Material.Count - 1; i >= 0; i--)
            {
                if (absorbed.Contains(pmx.Material[i]))
                    pmx.Material.RemoveAt(i);
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            var afterMap = PmxIndexMap.Build(pmx);
            int newTargetIdx = afterMap.IndexOf(targetMat);
            return new Dictionary<string, object>
            {
                ["targetIndex"] = newTargetIdx,
                ["targetName"] = targetMat.Name,
                ["mergedCount"] = absorbed.Count,
                ["movedFaces"] = movedFaces,
                ["targetFaceCount"] = targetMat.Faces.Count,
                ["remainingMaterials"] = pmx.Material.Count
            };
        }

        private object MaterialMergeSame(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            float tol = args.GetFloat("colorTolerance", 0.001f);
            bool ignoreName = args.GetBool("ignoreName", false);
            bool ignoreMemo = args.GetBool("ignoreMemo", true);

            var absorbed = new HashSet<IPXMaterial>(ReferenceEqualityComparer<IPXMaterial>.Instance);
            var remap = new Dictionary<IPXMaterial, IPXMaterial>(ReferenceEqualityComparer<IPXMaterial>.Instance);
            int groupsMerged = 0;

            for (int i = 0; i < pmx.Material.Count; i++)
            {
                var baseMat = pmx.Material[i];
                if (absorbed.Contains(baseMat)) continue;
                bool anyMerged = false;

                for (int j = i + 1; j < pmx.Material.Count; j++)
                {
                    var cand = pmx.Material[j];
                    if (absorbed.Contains(cand)) continue;
                    if (!MaterialsEquivalent(baseMat, cand, tol, ignoreName, ignoreMemo)) continue;

                    for (int fi = 0; fi < cand.Faces.Count; fi++)
                        baseMat.Faces.Add(cand.Faces[fi]);
                    cand.Faces.Clear();
                    absorbed.Add(cand);
                    remap[cand] = baseMat;
                    anyMerged = true;
                }

                if (anyMerged) groupsMerged++;
            }

            if (absorbed.Count > 0)
            {
                // Remap morph offsets and softbodies
                for (int mi = 0; mi < pmx.Morph.Count; mi++)
                {
                    var m = pmx.Morph[mi];
                    if (!m.IsMaterial) continue;
                    for (int oi = 0; oi < m.Offsets.Count; oi++)
                    {
                        var off = m.Offsets[oi] as IPXMaterialMorphOffset;
                        if (off != null && off.Material != null && remap.TryGetValue(off.Material, out IPXMaterial target))
                            off.Material = target;
                    }
                }
                for (int si = 0; si < pmx.SoftBody.Count; si++)
                {
                    var sb = pmx.SoftBody[si];
                    if (sb.Material != null && remap.TryGetValue(sb.Material, out IPXMaterial target))
                        sb.Material = target;
                }
                for (int i = pmx.Material.Count - 1; i >= 0; i--)
                {
                    if (absorbed.Contains(pmx.Material[i]))
                        pmx.Material.RemoveAt(i);
                }

                ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);
            }

            return new Dictionary<string, object>
            {
                ["mergedGroups"] = groupsMerged,
                ["removedMaterials"] = absorbed.Count,
                ["remainingMaterials"] = pmx.Material.Count
            };
        }

        private object MaterialDuplicateParts(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var sourceIndices = ResolveMaterialIndicesArg(map, args, allowAllFallback: false);
            bool copyVertices = args.GetBool("copyVertices", true);
            bool copyMorphs = args.GetBool("copyMorphs", true);
            string newName = args.GetString("newName", null);
            string suffix = args.GetString("nameSuffix", "_copy");
            V3 offset = args.GetV3("offset", new V3(0f, 0f, 0f));

            var createdMatIndices = new List<int>();
            var cloneMap = new Dictionary<IPXVertex, List<IPXVertex>>(ReferenceEqualityComparer<IPXVertex>.Instance);
            int createdVertices = 0;
            int createdFaces = 0;

            for (int si = 0; si < sourceIndices.Length; si++)
            {
                var srcMat = pmx.Material[sourceIndices[si]];
                var dstMat = CloneMaterialProperties(ctx, srcMat);
                dstMat.Name = (!string.IsNullOrEmpty(newName) && sourceIndices.Length == 1)
                    ? newName
                    : (srcMat.Name + suffix);

                var localVertMap = new Dictionary<IPXVertex, IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
                for (int fi = 0; fi < srcMat.Faces.Count; fi++)
                {
                    var sf = srcMat.Faces[fi];
                    if (sf == null) continue;
                    var nf = ctx.Builder.Face();
                    if (copyVertices)
                    {
                        nf.Vertex1 = GetOrCloneVertex(ctx, pmx, sf.Vertex1, offset, localVertMap, cloneMap, ref createdVertices);
                        nf.Vertex2 = GetOrCloneVertex(ctx, pmx, sf.Vertex2, offset, localVertMap, cloneMap, ref createdVertices);
                        nf.Vertex3 = GetOrCloneVertex(ctx, pmx, sf.Vertex3, offset, localVertMap, cloneMap, ref createdVertices);
                    }
                    else
                    {
                        nf.Vertex1 = sf.Vertex1;
                        nf.Vertex2 = sf.Vertex2;
                        nf.Vertex3 = sf.Vertex3;
                    }
                    dstMat.Faces.Add(nf);
                    createdFaces++;
                }

                pmx.Material.Add(dstMat);
                createdMatIndices.Add(pmx.Material.Count - 1);
            }

            int duplicatedMorphOffsets = 0;
            if (copyVertices && copyMorphs && cloneMap.Count > 0)
                duplicatedMorphOffsets = DuplicateMorphOffsetsForClones(ctx, pmx, cloneMap);

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["index"] = createdMatIndices.Count > 0 ? createdMatIndices[0] : -1,
                ["createdMaterialIndices"] = createdMatIndices.ToArray(),
                ["createdVertices"] = createdVertices,
                ["createdFaces"] = createdFaces,
                ["duplicatedMorphOffsets"] = duplicatedMorphOffsets,
                ["totalMaterials"] = pmx.Material.Count
            };
        }

        private object MaterialSplitBySelection(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            bool dupSharedVerts = args.GetBool("duplicateSharedVertices", false);

            int[] faceIndices = args.GetIntArray("faceIndices") ?? args.GetIntArray("indices");
            if (faceIndices == null || faceIndices.Length == 0)
            {
                faceIndices = ctx.RunOnUi(() => ctx.Connector.View.PmxView.GetSelectedFaceIndices()) ?? new int[0];
            }
            if (faceIndices.Length == 0)
            {
                // Fallback: derive faces whose all 3 vertices are selected
                var selVerts = ctx.RunOnUi(() => ctx.Connector.View.PmxView.GetSelectedVertexIndices()) ?? new int[0];
                if (selVerts.Length > 0)
                {
                    var vset = new HashSet<int>(selVerts);
                    var derived = new List<int>();
                    for (int mi = 0; mi < pmx.Material.Count; mi++)
                    {
                        var faces = pmx.Material[mi].Faces;
                        int baseIdx = map.MaterialFaceStart[mi];
                        for (int fi = 0; fi < faces.Count; fi++)
                        {
                            var f = faces[fi];
                            if (f != null && vset.Contains(map.IndexOf(f.Vertex1)) &&
                                vset.Contains(map.IndexOf(f.Vertex2)) && vset.Contains(map.IndexOf(f.Vertex3)))
                                derived.Add(baseIdx + fi);
                        }
                    }
                    faceIndices = derived.ToArray();
                }
            }

            if (faceIndices.Length == 0)
                throw new BridgeException("INVALID_STATE", "No selected faces (or fully selected vertex triangles) to split.");

            var perMat = new Dictionary<int, List<int>>();
            var seen = new HashSet<int>();
            int firstSourceMat = -1;
            for (int i = 0; i < faceIndices.Length; i++)
            {
                int g = faceIndices[i];
                if (!seen.Add(g)) continue;
                if (!map.TryResolveGlobalFaceIndex(g, out int mi, out int li))
                    throw new BridgeException("OUT_OF_RANGE", "Face index " + g + " out of range.");
                if (firstSourceMat < 0) firstSourceMat = mi;
                if (!perMat.TryGetValue(mi, out List<int> list))
                {
                    list = new List<int>();
                    perMat[mi] = list;
                }
                list.Add(li);
            }

            int templateIdx = args.Has("sourceMaterial")
                ? map.ResolveMaterial(args.GetRaw("sourceMaterial"))
                : firstSourceMat;
            var templateMat = pmx.Material[templateIdx];

            var newMat = CloneMaterialProperties(ctx, templateMat);
            newMat.Name = args.GetString("name", templateMat.Name + "_split");
            if (args.Has("nameE")) newMat.NameE = args.GetString("nameE", "");

            int movedFaces = 0;
            foreach (var kv in perMat)
            {
                var srcFaces = pmx.Material[kv.Key].Faces;
                var list = kv.Value;
                list.Sort();
                for (int i = 0; i < list.Count; i++)
                {
                    newMat.Faces.Add(srcFaces[list[i]]);
                    movedFaces++;
                }
                for (int i = list.Count - 1; i >= 0; i--)
                    srcFaces.RemoveAt(list[i]);
            }

            int createdVerts = 0;
            if (dupSharedVerts)
            {
                // Collect vertices still used by remaining materials
                var remainingUsed = new HashSet<IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
                for (int mi = 0; mi < pmx.Material.Count; mi++)
                {
                    var faces = pmx.Material[mi].Faces;
                    for (int fi = 0; fi < faces.Count; fi++)
                    {
                        var f = faces[fi];
                        if (f == null) continue;
                        if (f.Vertex1 != null) remainingUsed.Add(f.Vertex1);
                        if (f.Vertex2 != null) remainingUsed.Add(f.Vertex2);
                        if (f.Vertex3 != null) remainingUsed.Add(f.Vertex3);
                    }
                }

                var localMap = new Dictionary<IPXVertex, IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
                var cloneMap = new Dictionary<IPXVertex, List<IPXVertex>>(ReferenceEqualityComparer<IPXVertex>.Instance);
                var zero = new V3(0f, 0f, 0f);
                for (int fi = 0; fi < newMat.Faces.Count; fi++)
                {
                    var f = newMat.Faces[fi];
                    if (f == null) continue;
                    if (f.Vertex1 != null && remainingUsed.Contains(f.Vertex1))
                        f.Vertex1 = GetOrCloneVertex(ctx, pmx, f.Vertex1, zero, localMap, cloneMap, ref createdVerts);
                    if (f.Vertex2 != null && remainingUsed.Contains(f.Vertex2))
                        f.Vertex2 = GetOrCloneVertex(ctx, pmx, f.Vertex2, zero, localMap, cloneMap, ref createdVerts);
                    if (f.Vertex3 != null && remainingUsed.Contains(f.Vertex3))
                        f.Vertex3 = GetOrCloneVertex(ctx, pmx, f.Vertex3, zero, localMap, cloneMap, ref createdVerts);
                }
                if (cloneMap.Count > 0)
                    DuplicateMorphOffsetsForClones(ctx, pmx, cloneMap);
            }

            pmx.Material.Add(newMat);
            int newIndex = pmx.Material.Count - 1;

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["index"] = newIndex,
                ["name"] = newMat.Name,
                ["movedFaces"] = movedFaces,
                ["createdVertices"] = createdVerts,
                ["totalMaterials"] = pmx.Material.Count
            };
        }

        private object MaterialSetTextures(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var indices = ResolveMaterialIndicesArg(map, args, allowAllFallback: args.GetBool("all", false));

            bool setTex = args.ContainsKey("tex");
            bool setToon = args.ContainsKey("toon");
            bool setSphere = args.ContainsKey("sphere");
            bool setSphereMode = args.Has("sphereMode");

            string tex = args.GetString("tex", "");
            string toon = args.GetString("toon", "");
            string sphere = args.GetString("sphere", "");
            SphereType sphereMode = setSphereMode ? ParseSphereType(args.GetRaw("sphereMode")) : SphereType.None;

            for (int i = 0; i < indices.Length; i++)
            {
                var m = pmx.Material[indices[i]];
                if (setTex) m.Tex = tex ?? "";
                if (setToon) m.Toon = toon ?? "";
                if (setSphere) m.Sphere = sphere ?? "";
                if (setSphereMode) m.SphereMode = sphereMode;
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.Material, indices, UpdateObject.Material, ModelRefreshKind.Material);

            return new Dictionary<string, object>
            {
                ["updated"] = indices.Length,
                ["indices"] = indices
            };
        }

        private object MaterialSetBothSided(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);

            bool value = args.Has("bothDraw")
                ? args.GetBool("bothDraw", true)
                : (args.Has("enabled") ? args.GetBool("enabled", true) : args.GetBool("value", true));

            int[] indices;
            if (args.GetBool("selectedOnly", false))
            {
                indices = ctx.RunOnUi(() => ctx.Connector.Form.GetSelectedMaterialIndices()) ?? new int[0];
            }
            else
            {
                indices = ResolveMaterialIndicesArg(map, args, allowAllFallback: true);
            }

            for (int i = 0; i < indices.Length; i++)
                pmx.Material[indices[i]].BothDraw = value;

            if (indices.Length > 0)
                ctx.CommitPmx(pmx, PmxUpdateObject.Material, indices, UpdateObject.Material, ModelRefreshKind.Material);

            return new Dictionary<string, object>
            {
                ["updated"] = indices.Length,
                ["bothDraw"] = value,
                ["indices"] = indices
            };
        }

        // =====================================================================
        // Helpers: Serialization, Parsing, Weight/Cascade Math
        // =====================================================================

        internal static Dictionary<string, object> SerializeVertex(IPXVertex v, int idx, PmxIndexMap map, int uvaCount, string detail)
        {
            string wtype = GetWeightType(v);
            var d = new Dictionary<string, object>
            {
                ["index"] = idx,
                ["position"] = JsonCodec.V3ToArray(v.Position),
                ["normal"] = JsonCodec.V3ToArray(v.Normal),
                ["uv"] = JsonCodec.V2ToArray(v.UV),
                ["weightType"] = wtype
            };

            if (detail == "compact")
            {
                d["bone1"] = map.IndexOf(v.Bone1);
                d["weight1"] = JsonCodec.SanitizeFloat(v.Weight1);
                return d;
            }

            d["edgeScale"] = JsonCodec.SanitizeFloat(v.EdgeScale);
            d["weights"] = BuildWeightEntries(v, map);

            if (detail == "full")
            {
                var uvas = new List<object>();
                int n = Math.Max(0, Math.Min(4, uvaCount));
                if (n >= 1) uvas.Add(JsonCodec.V4ToArray(v.UVA1));
                if (n >= 2) uvas.Add(JsonCodec.V4ToArray(v.UVA2));
                if (n >= 3) uvas.Add(JsonCodec.V4ToArray(v.UVA3));
                if (n >= 4) uvas.Add(JsonCodec.V4ToArray(v.UVA4));
                d["uva"] = uvas;
                d["uva1"] = JsonCodec.V4ToArray(v.UVA1);
                d["uva2"] = JsonCodec.V4ToArray(v.UVA2);
                d["uva3"] = JsonCodec.V4ToArray(v.UVA3);
                d["uva4"] = JsonCodec.V4ToArray(v.UVA4);
                d["sdef"] = v.SDEF;
                d["qdef"] = v.QDEF;
                if (v.SDEF)
                {
                    d["sdefC"] = JsonCodec.V3ToArray(v.SDEF_C);
                    d["sdefR0"] = JsonCodec.V3ToArray(v.SDEF_R0);
                    d["sdefR1"] = JsonCodec.V3ToArray(v.SDEF_R1);
                }
            }

            return d;
        }

        private static Dictionary<string, object> SerializeVertexWeights(IPXVertex v, int idx, PmxIndexMap map)
        {
            float sum = (v.Bone1 != null ? v.Weight1 : 0f) +
                        (v.Bone2 != null ? v.Weight2 : 0f) +
                        (v.Bone3 != null ? v.Weight3 : 0f) +
                        (v.Bone4 != null ? v.Weight4 : 0f);
            var d = new Dictionary<string, object>
            {
                ["index"] = idx,
                ["weightType"] = GetWeightType(v),
                ["weights"] = BuildWeightEntries(v, map),
                ["sum"] = JsonCodec.SanitizeFloat(sum),
                ["sdef"] = v.SDEF,
                ["qdef"] = v.QDEF
            };
            if (v.SDEF)
            {
                d["sdefC"] = JsonCodec.V3ToArray(v.SDEF_C);
                d["sdefR0"] = JsonCodec.V3ToArray(v.SDEF_R0);
                d["sdefR1"] = JsonCodec.V3ToArray(v.SDEF_R1);
            }
            return d;
        }

        private static List<object> BuildWeightEntries(IPXVertex v, PmxIndexMap map)
        {
            var list = new List<object>(4);
            AddWeightEntry(list, 1, v.Bone1, v.Weight1, map);
            AddWeightEntry(list, 2, v.Bone2, v.Weight2, map);
            AddWeightEntry(list, 3, v.Bone3, v.Weight3, map);
            AddWeightEntry(list, 4, v.Bone4, v.Weight4, map);
            return list;
        }

        private static void AddWeightEntry(List<object> list, int slot, IPXBone b, float w, PmxIndexMap map)
        {
            if (b == null && Math.Abs(w) < 1e-7f) return;
            list.Add(new Dictionary<string, object>
            {
                ["slot"] = slot,
                ["bone"] = map.IndexOf(b),
                ["boneName"] = b != null ? b.Name : null,
                ["weight"] = JsonCodec.SanitizeFloat(w)
            });
        }

        internal static string GetWeightType(IPXVertex v)
        {
            if (v.SDEF) return "SDEF";
            if (v.QDEF) return "QDEF";
            if (v.Bone3 != null || v.Bone4 != null) return "BDEF4";
            if (v.Bone2 != null) return "BDEF2";
            return "BDEF1";
        }

        private static float GetBoneWeightOnVertex(IPXVertex v, IPXBone bone)
        {
            float sum = 0f;
            if (ReferenceEquals(v.Bone1, bone)) sum += v.Weight1;
            if (ReferenceEquals(v.Bone2, bone)) sum += v.Weight2;
            if (ReferenceEquals(v.Bone3, bone)) sum += v.Weight3;
            if (ReferenceEquals(v.Bone4, bone)) sum += v.Weight4;
            return sum;
        }

        private static IPXVertex CreateVertexFromArgs(BridgeContext ctx, PmxIndexMap map, JsonArgs args)
        {
            var v = ctx.Builder.Vertex();
            v.Position = args.GetV3("position", new V3(0f, 0f, 0f));
            v.Normal = args.GetV3("normal", new V3(0f, 1f, 0f));
            v.UV = args.GetV2("uv", new V2(0f, 0f));
            v.EdgeScale = args.GetFloat("edgeScale", 1f);
            if (map.Pmx.Bone.Count > 0)
            {
                v.Bone1 = map.Pmx.Bone[0];
                v.Weight1 = 1f;
            }
            ApplyVertexProps(v, map, args);
            return v;
        }

        private static bool ApplyVertexProps(IPXVertex v, PmxIndexMap map, JsonArgs args)
        {
            if (args.Has("position")) v.Position = args.GetV3("position", v.Position);
            if (args.Has("normal")) v.Normal = args.GetV3("normal", v.Normal);
            if (args.Has("uv")) v.UV = args.GetV2("uv", v.UV);
            if (args.Has("edgeScale")) v.EdgeScale = args.GetFloat("edgeScale", v.EdgeScale);

            if (args.Has("uva"))
            {
                var uvas = args.GetList("uva");
                if (uvas != null)
                {
                    if (uvas.Count >= 1) v.UVA1 = JsonCodec.ParseV4(uvas[0], v.UVA1);
                    if (uvas.Count >= 2) v.UVA2 = JsonCodec.ParseV4(uvas[1], v.UVA2);
                    if (uvas.Count >= 3) v.UVA3 = JsonCodec.ParseV4(uvas[2], v.UVA3);
                    if (uvas.Count >= 4) v.UVA4 = JsonCodec.ParseV4(uvas[3], v.UVA4);
                }
            }
            if (args.Has("uva1")) v.UVA1 = args.GetV4("uva1", v.UVA1);
            if (args.Has("uva2")) v.UVA2 = args.GetV4("uva2", v.UVA2);
            if (args.Has("uva3")) v.UVA3 = args.GetV4("uva3", v.UVA3);
            if (args.Has("uva4")) v.UVA4 = args.GetV4("uva4", v.UVA4);

            bool touchedWeights = args.Has("weights") || args.Has("weightType") ||
                                  args.Has("bone1") || args.Has("bone2") || args.Has("bone3") || args.Has("bone4") ||
                                  args.Has("weight1") || args.Has("weight2") || args.Has("weight3") || args.Has("weight4") ||
                                  args.Has("sdef") || args.Has("qdef") ||
                                  args.Has("sdefC") || args.Has("sdefR0") || args.Has("sdefR1");
            if (touchedWeights)
                ApplyVertexWeights(v, map, args);
            return touchedWeights;
        }

        private static void ApplyVertexWeights(IPXVertex v, PmxIndexMap map, JsonArgs args)
        {
            if (args.Has("weights"))
            {
                var entries = args.GetArgsList("weights");
                if (entries == null)
                    throw new BridgeException("INVALID_PARAMS", "Parameter 'weights' must be an array of { bone, weight } objects.");

                var bones = new IPXBone[4];
                var weights = new float[4];
                int n = Math.Min(4, entries.Count);
                for (int i = 0; i < n; i++)
                {
                    var e = entries[i];
                    object bKey = e.GetRaw("bone");
                    if (bKey != null)
                    {
                        if (JsonCodec.TryToInt(bKey, out int bi) && bi < 0)
                            bones[i] = null;
                        else
                            bones[i] = map.ResolveBoneObj(bKey);
                    }
                    weights[i] = e.GetFloat("weight", 0f);
                }

                v.Bone1 = bones[0]; v.Weight1 = weights[0];
                v.Bone2 = bones[1]; v.Weight2 = weights[1];
                v.Bone3 = bones[2]; v.Weight3 = weights[2];
                v.Bone4 = bones[3]; v.Weight4 = weights[3];
            }
            else
            {
                if (args.ContainsKey("bone1")) v.Bone1 = ResolveNullableBone(map, args.GetRaw("bone1"));
                if (args.ContainsKey("bone2")) v.Bone2 = ResolveNullableBone(map, args.GetRaw("bone2"));
                if (args.ContainsKey("bone3")) v.Bone3 = ResolveNullableBone(map, args.GetRaw("bone3"));
                if (args.ContainsKey("bone4")) v.Bone4 = ResolveNullableBone(map, args.GetRaw("bone4"));
                if (args.Has("weight1")) v.Weight1 = args.GetFloat("weight1", v.Weight1);
                if (args.Has("weight2")) v.Weight2 = args.GetFloat("weight2", v.Weight2);
                if (args.Has("weight3")) v.Weight3 = args.GetFloat("weight3", v.Weight3);
                if (args.Has("weight4")) v.Weight4 = args.GetFloat("weight4", v.Weight4);
            }

            if (args.Has("weightType"))
            {
                string wt = (args.GetString("weightType", "") ?? "").Trim().ToUpperInvariant();
                if (wt == "SDEF") { v.SDEF = true; v.QDEF = false; }
                else if (wt == "QDEF") { v.SDEF = false; v.QDEF = true; }
                else if (wt == "BDEF1") { v.SDEF = false; v.QDEF = false; v.Bone2 = null; v.Bone3 = null; v.Bone4 = null; v.Weight2 = 0f; v.Weight3 = 0f; v.Weight4 = 0f; }
                else if (wt == "BDEF2") { v.SDEF = false; v.QDEF = false; v.Bone3 = null; v.Bone4 = null; v.Weight3 = 0f; v.Weight4 = 0f; }
                else if (wt == "BDEF4") { v.SDEF = false; v.QDEF = false; }
            }
            if (args.Has("sdef")) v.SDEF = args.GetBool("sdef", v.SDEF);
            if (args.Has("qdef")) v.QDEF = args.GetBool("qdef", v.QDEF);
            if (args.Has("sdefC")) v.SDEF_C = args.GetV3("sdefC", v.SDEF_C);
            if (args.Has("sdefR0")) v.SDEF_R0 = args.GetV3("sdefR0", v.SDEF_R0);
            if (args.Has("sdefR1")) v.SDEF_R1 = args.GetV3("sdefR1", v.SDEF_R1);

            if (args.GetBool("normalize", true))
            {
                IPXBone fallback = map.Pmx.Bone.Count > 0 ? map.Pmx.Bone[0] : null;
                NormalizeSingleVertexWeights(v, 1e-5f, fallback);
            }
        }

        internal static IPXBone ResolveNullableBone(PmxIndexMap map, object key)
        {
            if (key == null) return null;
            if (key is string s && string.IsNullOrWhiteSpace(s)) return null;
            if (JsonCodec.TryToInt(key, out int bi) && bi < 0) return null;
            return map.ResolveBoneObj(key);
        }

        private static int NormalizeSingleVertexWeights(IPXVertex v, float eps, IPXBone fallbackBone)
        {
            var bones = new IPXBone[] { v.Bone1, v.Bone2, v.Bone3, v.Bone4 };
            var weights = new float[] { v.Weight1, v.Weight2, v.Weight3, v.Weight4 };

            var mergedBones = new List<IPXBone>(4);
            var mergedWeights = new List<float>(4);

            for (int i = 0; i < 4; i++)
            {
                if (bones[i] == null) continue;
                float w = SanitizeFinite(weights[i]);
                if (w < 0f) w = 0f;

                int existing = -1;
                for (int j = 0; j < mergedBones.Count; j++)
                {
                    if (ReferenceEquals(mergedBones[j], bones[i]))
                    {
                        existing = j;
                        break;
                    }
                }
                if (existing >= 0) mergedWeights[existing] += w;
                else { mergedBones.Add(bones[i]); mergedWeights.Add(w); }
            }

            float sum = 0f;
            for (int i = 0; i < mergedWeights.Count; i++) sum += mergedWeights[i];

            int status = 0;
            if (sum <= eps)
            {
                if (mergedBones.Count > 0)
                {
                    mergedWeights[0] = 1f;
                    for (int i = 1; i < mergedWeights.Count; i++) mergedWeights[i] = 0f;
                    status = 2;
                }
                else if (fallbackBone != null)
                {
                    mergedBones.Add(fallbackBone);
                    mergedWeights.Add(1f);
                    status = 2;
                }
            }
            else if (Math.Abs(sum - 1f) > eps || mergedBones.Count != CountNonNullBones(bones))
            {
                for (int i = 0; i < mergedWeights.Count; i++)
                    mergedWeights[i] /= sum;
                status = 1;
            }

            v.Bone1 = mergedBones.Count > 0 ? mergedBones[0] : null;
            v.Weight1 = mergedWeights.Count > 0 ? mergedWeights[0] : 0f;
            v.Bone2 = mergedBones.Count > 1 ? mergedBones[1] : null;
            v.Weight2 = mergedWeights.Count > 1 ? mergedWeights[1] : 0f;
            v.Bone3 = mergedBones.Count > 2 ? mergedBones[2] : null;
            v.Weight3 = mergedWeights.Count > 2 ? mergedWeights[2] : 0f;
            v.Bone4 = mergedBones.Count > 3 ? mergedBones[3] : null;
            v.Weight4 = mergedWeights.Count > 3 ? mergedWeights[3] : 0f;
            return status;
        }

        private static int CountNonNullBones(IPXBone[] bones)
        {
            int c = 0;
            for (int i = 0; i < bones.Length; i++) if (bones[i] != null) c++;
            return c;
        }

        internal static void DeleteVerticesCascade(
            IPXPmx pmx,
            HashSet<IPXVertex> toDelete,
            out int removedFaces,
            out int removedMorphOffsets,
            out int removedSoftBodyRefs)
        {
            removedFaces = 0;
            removedMorphOffsets = 0;
            removedSoftBodyRefs = 0;

            if (toDelete == null || toDelete.Count == 0) return;

            for (int mi = 0; mi < pmx.Material.Count; mi++)
            {
                var faces = pmx.Material[mi].Faces;
                for (int fi = faces.Count - 1; fi >= 0; fi--)
                {
                    var f = faces[fi];
                    if (f == null ||
                        (f.Vertex1 != null && toDelete.Contains(f.Vertex1)) ||
                        (f.Vertex2 != null && toDelete.Contains(f.Vertex2)) ||
                        (f.Vertex3 != null && toDelete.Contains(f.Vertex3)))
                    {
                        faces.RemoveAt(fi);
                        removedFaces++;
                    }
                }
            }

            for (int mi = 0; mi < pmx.Morph.Count; mi++)
            {
                var m = pmx.Morph[mi];
                if (m.IsVertex)
                {
                    for (int oi = m.Offsets.Count - 1; oi >= 0; oi--)
                    {
                        var off = m.Offsets[oi] as IPXVertexMorphOffset;
                        if (off != null && off.Vertex != null && toDelete.Contains(off.Vertex))
                        {
                            m.Offsets.RemoveAt(oi);
                            removedMorphOffsets++;
                        }
                    }
                }
                else if (m.IsUV)
                {
                    for (int oi = m.Offsets.Count - 1; oi >= 0; oi--)
                    {
                        var off = m.Offsets[oi] as IPXUVMorphOffset;
                        if (off != null && off.Vertex != null && toDelete.Contains(off.Vertex))
                        {
                            m.Offsets.RemoveAt(oi);
                            removedMorphOffsets++;
                        }
                    }
                }
            }

            for (int si = 0; si < pmx.SoftBody.Count; si++)
            {
                var sb = pmx.SoftBody[si];
                for (int ai = sb.Anchors.Count - 1; ai >= 0; ai--)
                {
                    var a = sb.Anchors[ai];
                    if (a != null && a.Vertex != null && toDelete.Contains(a.Vertex))
                    {
                        sb.Anchors.RemoveAt(ai);
                        removedSoftBodyRefs++;
                    }
                }
                for (int pi = sb.Pins.Count - 1; pi >= 0; pi--)
                {
                    if (sb.Pins[pi] != null && toDelete.Contains(sb.Pins[pi]))
                    {
                        sb.Pins.RemoveAt(pi);
                        removedSoftBodyRefs++;
                    }
                }
            }

            for (int vi = pmx.Vertex.Count - 1; vi >= 0; vi--)
            {
                if (toDelete.Contains(pmx.Vertex[vi]))
                    pmx.Vertex.RemoveAt(vi);
            }
        }

        private static int DeleteUnreferencedVertices(IPXPmx pmx)
        {
            var used = new HashSet<IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
            for (int mi = 0; mi < pmx.Material.Count; mi++)
            {
                var faces = pmx.Material[mi].Faces;
                for (int fi = 0; fi < faces.Count; fi++)
                {
                    var f = faces[fi];
                    if (f == null) continue;
                    if (f.Vertex1 != null) used.Add(f.Vertex1);
                    if (f.Vertex2 != null) used.Add(f.Vertex2);
                    if (f.Vertex3 != null) used.Add(f.Vertex3);
                }
            }

            var orphans = new HashSet<IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
            for (int vi = 0; vi < pmx.Vertex.Count; vi++)
            {
                var v = pmx.Vertex[vi];
                if (v != null && !used.Contains(v))
                    orphans.Add(v);
            }

            if (orphans.Count == 0) return 0;
            DeleteVerticesCascade(pmx, orphans, out _, out _, out _);
            return orphans.Count;
        }

        private static List<int> ResolveTargetVertexIndices(BridgeContext ctx, IPXPmx pmx, JsonArgs args, bool requiredIfEmpty)
        {
            if (args.Has("indices"))
            {
                var arr = args.GetIntArray("indices");
                return arr != null ? new List<int>(arr) : new List<int>();
            }
            if (args.Has("index"))
            {
                return new List<int> { args.RequireInt("index") };
            }
            if (args.GetBool("selectedOnly", false))
            {
                var sel = ctx.RunOnUi(() => ctx.Connector.View.PmxView.GetSelectedVertexIndices()) ?? new int[0];
                return new List<int>(sel);
            }
            if (requiredIfEmpty)
                throw new BridgeException("INVALID_PARAMS", "Provide 'indices', 'index', or 'selectedOnly: true'.");
            return null;
        }

        private static IPXVertex CloneVertex(BridgeContext ctx, IPXVertex src, V3 offset = null)
        {
            var dst = ctx.Builder.Vertex();
            dst.Position = src.Position != null
                ? new V3(src.Position.X + (offset?.X ?? 0f), src.Position.Y + (offset?.Y ?? 0f), src.Position.Z + (offset?.Z ?? 0f))
                : new V3(offset?.X ?? 0f, offset?.Y ?? 0f, offset?.Z ?? 0f);
            dst.Normal = src.Normal != null ? new V3(src.Normal.X, src.Normal.Y, src.Normal.Z) : new V3(0f, 1f, 0f);
            dst.UV = src.UV != null ? new V2(src.UV.X, src.UV.Y) : new V2(0f, 0f);
            if (src.UVA1 != null) dst.UVA1 = new V4(src.UVA1.X, src.UVA1.Y, src.UVA1.Z, src.UVA1.W);
            if (src.UVA2 != null) dst.UVA2 = new V4(src.UVA2.X, src.UVA2.Y, src.UVA2.Z, src.UVA2.W);
            if (src.UVA3 != null) dst.UVA3 = new V4(src.UVA3.X, src.UVA3.Y, src.UVA3.Z, src.UVA3.W);
            if (src.UVA4 != null) dst.UVA4 = new V4(src.UVA4.X, src.UVA4.Y, src.UVA4.Z, src.UVA4.W);
            dst.Bone1 = src.Bone1; dst.Weight1 = src.Weight1;
            dst.Bone2 = src.Bone2; dst.Weight2 = src.Weight2;
            dst.Bone3 = src.Bone3; dst.Weight3 = src.Weight3;
            dst.Bone4 = src.Bone4; dst.Weight4 = src.Weight4;
            dst.SDEF = src.SDEF;
            dst.QDEF = src.QDEF;
            if (src.SDEF_C != null) dst.SDEF_C = new V3(src.SDEF_C.X, src.SDEF_C.Y, src.SDEF_C.Z);
            if (src.SDEF_R0 != null) dst.SDEF_R0 = new V3(src.SDEF_R0.X, src.SDEF_R0.Y, src.SDEF_R0.Z);
            if (src.SDEF_R1 != null) dst.SDEF_R1 = new V3(src.SDEF_R1.X, src.SDEF_R1.Y, src.SDEF_R1.Z);
            dst.EdgeScale = src.EdgeScale;
            return dst;
        }

        private static IPXVertex GetOrCloneVertex(
            BridgeContext ctx,
            IPXPmx pmx,
            IPXVertex src,
            V3 offset,
            Dictionary<IPXVertex, IPXVertex> localMap,
            Dictionary<IPXVertex, List<IPXVertex>> globalCloneMap,
            ref int createdCount)
        {
            if (src == null) return null;
            if (localMap.TryGetValue(src, out IPXVertex existing))
                return existing;
            var clone = CloneVertex(ctx, src, offset);
            pmx.Vertex.Add(clone);
            localMap[src] = clone;
            if (!globalCloneMap.TryGetValue(src, out List<IPXVertex> list))
            {
                list = new List<IPXVertex>();
                globalCloneMap[src] = list;
            }
            list.Add(clone);
            createdCount++;
            return clone;
        }

        private static IPXVertex SplitVertexForMaterial(
            BridgeContext ctx,
            IPXPmx pmx,
            IPXVertex v,
            int matIdx,
            HashSet<IPXVertex> allowed,
            Dictionary<IPXVertex, int> firstMatOwner,
            Dictionary<IPXVertex, IPXVertex> matClones,
            Dictionary<IPXVertex, List<IPXVertex>> cloneMap,
            ref int createdCount)
        {
            if (v == null) return null;
            if (allowed != null && !allowed.Contains(v)) return v;

            if (!firstMatOwner.TryGetValue(v, out int ownerMat))
            {
                firstMatOwner[v] = matIdx;
                return v;
            }
            if (ownerMat == matIdx) return v;

            if (matClones.TryGetValue(v, out IPXVertex existingClone))
                return existingClone;

            var clone = CloneVertex(ctx, v);
            pmx.Vertex.Add(clone);
            matClones[v] = clone;
            if (!cloneMap.TryGetValue(v, out List<IPXVertex> list))
            {
                list = new List<IPXVertex>();
                cloneMap[v] = list;
            }
            list.Add(clone);
            createdCount++;
            return clone;
        }

        private static IPXVertex SplitVertexForFace(
            BridgeContext ctx,
            IPXPmx pmx,
            IPXVertex v,
            HashSet<IPXVertex> allowed,
            HashSet<IPXVertex> used,
            Dictionary<IPXVertex, List<IPXVertex>> cloneMap,
            ref int createdCount)
        {
            if (v == null) return null;
            if (allowed != null && !allowed.Contains(v)) return v;
            if (used.Add(v)) return v;

            var clone = CloneVertex(ctx, v);
            pmx.Vertex.Add(clone);
            if (!cloneMap.TryGetValue(v, out List<IPXVertex> list))
            {
                list = new List<IPXVertex>();
                cloneMap[v] = list;
            }
            list.Add(clone);
            createdCount++;
            return clone;
        }

        private static int DuplicateMorphOffsetsForClones(
            BridgeContext ctx,
            IPXPmx pmx,
            Dictionary<IPXVertex, List<IPXVertex>> cloneMap)
        {
            int added = 0;
            for (int mi = 0; mi < pmx.Morph.Count; mi++)
            {
                var m = pmx.Morph[mi];
                int origCount = m.Offsets.Count;
                if (m.IsVertex)
                {
                    for (int oi = 0; oi < origCount; oi++)
                    {
                        var off = m.Offsets[oi] as IPXVertexMorphOffset;
                        if (off == null || off.Vertex == null) continue;
                        if (!cloneMap.TryGetValue(off.Vertex, out List<IPXVertex> clones)) continue;
                        for (int ci = 0; ci < clones.Count; ci++)
                        {
                            var copy = ctx.Builder.VertexMorphOffset(clones[ci], new V3(off.Offset.X, off.Offset.Y, off.Offset.Z));
                            m.Offsets.Add(copy);
                            added++;
                        }
                    }
                }
                else if (m.IsUV)
                {
                    for (int oi = 0; oi < origCount; oi++)
                    {
                        var off = m.Offsets[oi] as IPXUVMorphOffset;
                        if (off == null || off.Vertex == null) continue;
                        if (!cloneMap.TryGetValue(off.Vertex, out List<IPXVertex> clones)) continue;
                        for (int ci = 0; ci < clones.Count; ci++)
                        {
                            var copy = ctx.Builder.UVMorphOffset(clones[ci], new V4(off.Offset.X, off.Offset.Y, off.Offset.Z, off.Offset.W));
                            m.Offsets.Add(copy);
                            added++;
                        }
                    }
                }
            }
            return added;
        }

        private static Dictionary<string, object> SerializeFace(
            IPXFace f,
            int globalIdx,
            int matIdx,
            int localIdx,
            IPXPmx pmx,
            PmxIndexMap map,
            string detail)
        {
            int v1 = map.IndexOf(f?.Vertex1);
            int v2 = map.IndexOf(f?.Vertex2);
            int v3 = map.IndexOf(f?.Vertex3);

            var d = new Dictionary<string, object>
            {
                ["index"] = globalIdx,
                ["materialIndex"] = matIdx,
                ["localIndex"] = localIdx,
                ["vertices"] = new[] { v1, v2, v3 }
            };

            if (detail == "compact") return d;

            d["materialName"] = (matIdx >= 0 && matIdx < pmx.Material.Count) ? pmx.Material[matIdx].Name : null;
            if (f != null && f.Vertex1?.Position != null && f.Vertex2?.Position != null && f.Vertex3?.Position != null)
            {
                var p1 = f.Vertex1.Position;
                var p2 = f.Vertex2.Position;
                var p3 = f.Vertex3.Position;
                d["center"] = new[]
                {
                    JsonCodec.SanitizeFloat((p1.X + p2.X + p3.X) / 3f),
                    JsonCodec.SanitizeFloat((p1.Y + p2.Y + p3.Y) / 3f),
                    JsonCodec.SanitizeFloat((p1.Z + p2.Z + p3.Z) / 3f)
                };
                d["area"] = JsonCodec.SanitizeDouble(ComputeFaceArea(p1, p2, p3));

                double e1x = p2.X - p1.X, e1y = p2.Y - p1.Y, e1z = p2.Z - p1.Z;
                double e2x = p3.X - p1.X, e2y = p3.Y - p1.Y, e2z = p3.Z - p1.Z;
                double nx = e1y * e2z - e1z * e2y;
                double ny = e1z * e2x - e1x * e2z;
                double nz = e1x * e2y - e1y * e2x;
                double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (len > 1e-12)
                    d["normal"] = new[] { (float)(nx / len), (float)(ny / len), (float)(nz / len) };
                else
                    d["normal"] = new[] { 0f, 0f, 0f };

                if (detail == "full")
                {
                    d["positions"] = new object[]
                    {
                        JsonCodec.V3ToArray(p1),
                        JsonCodec.V3ToArray(p2),
                        JsonCodec.V3ToArray(p3)
                    };
                }
            }

            return d;
        }

        private static void AddFaceToMaterial(BridgeContext ctx, IPXPmx pmx, int matIdx, int v1, int v2, int v3)
        {
            ValidateRange(v1, pmx.Vertex.Count, "vertex");
            ValidateRange(v2, pmx.Vertex.Count, "vertex");
            ValidateRange(v3, pmx.Vertex.Count, "vertex");
            var f = ctx.Builder.Face();
            f.Vertex1 = pmx.Vertex[v1];
            f.Vertex2 = pmx.Vertex[v2];
            f.Vertex3 = pmx.Vertex[v3];
            pmx.Material[matIdx].Faces.Add(f);
        }

        private static int[] ParseFaceTriple(JsonArgs args)
        {
            var arr = args.GetIntArray("vertices");
            if (arr != null && arr.Length >= 3)
                return new[] { arr[0], arr[1], arr[2] };
            if (args.Has("v1") && args.Has("v2") && args.Has("v3"))
                return new[] { args.RequireInt("v1"), args.RequireInt("v2"), args.RequireInt("v3") };
            throw new BridgeException("INVALID_PARAMS", "Provide 'vertices: [v1, v2, v3]' or 'v1', 'v2', 'v3'.");
        }

        private static int[] ParseTripleRaw(object raw)
        {
            if (raw is IEnumerable en && !(raw is string) && !(raw is IDictionary))
            {
                var list = new List<int>(3);
                foreach (var item in en)
                {
                    if (JsonCodec.TryToInt(item, out int n)) list.Add(n);
                }
                if (list.Count >= 3) return new[] { list[0], list[1], list[2] };
            }
            if (raw is IDictionary<string, object> dict)
                return ParseFaceTriple(new JsonArgs(dict));
            throw new BridgeException("INVALID_PARAMS", "Each face entry must be a [v1, v2, v3] array.");
        }

        private static List<IPXFace> CollectTargetFaces(BridgeContext ctx, IPXPmx pmx, PmxIndexMap map, JsonArgs args)
        {
            var result = new List<IPXFace>();
            if (args.Has("indices"))
            {
                var globals = args.GetIntArray("indices");
                for (int i = 0; i < globals.Length; i++)
                {
                    if (!map.TryResolveGlobalFaceIndex(globals[i], out int mi, out int li))
                        throw new BridgeException("OUT_OF_RANGE", "Face index " + globals[i] + " out of range.");
                    result.Add(pmx.Material[mi].Faces[li]);
                }
                return result;
            }
            if (args.Has("material"))
            {
                int mi = map.ResolveMaterial(args.GetRaw("material"));
                var faces = pmx.Material[mi].Faces;
                for (int fi = 0; fi < faces.Count; fi++) result.Add(faces[fi]);
                return result;
            }
            if (args.GetBool("all", false))
            {
                for (int mi = 0; mi < pmx.Material.Count; mi++)
                {
                    var faces = pmx.Material[mi].Faces;
                    for (int fi = 0; fi < faces.Count; fi++) result.Add(faces[fi]);
                }
                return result;
            }
            var sel = ctx.RunOnUi(() => ctx.Connector.View.PmxView.GetSelectedFaceIndices()) ?? new int[0];
            for (int i = 0; i < sel.Length; i++)
            {
                if (map.TryResolveGlobalFaceIndex(sel[i], out int mi, out int li))
                    result.Add(pmx.Material[mi].Faces[li]);
            }
            return result;
        }

        private static Dictionary<string, object> SerializeMaterial(IPXMaterial m, int idx, PmxIndexMap map, string detail)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = idx,
                ["name"] = m.Name ?? "",
                ["nameE"] = m.NameE ?? "",
                ["faceCount"] = m.Faces?.Count ?? 0,
                ["diffuse"] = JsonCodec.V4ToArray(m.Diffuse),
                ["alpha"] = m.Diffuse != null ? JsonCodec.SanitizeFloat(m.Diffuse.W) : 1f,
                ["bothDraw"] = m.BothDraw,
                ["edge"] = m.Edge,
                ["tex"] = m.Tex ?? "",
                ["sphere"] = m.Sphere ?? "",
                ["sphereMode"] = m.SphereMode.ToString(),
                ["toon"] = m.Toon ?? ""
            };

            if (detail == "compact") return d;

            d["specular"] = JsonCodec.V3ToArray(m.Specular);
            d["power"] = JsonCodec.SanitizeFloat(m.Power);
            d["ambient"] = JsonCodec.V3ToArray(m.Ambient);
            d["shadow"] = m.Shadow;
            d["selfShadowMap"] = m.SelfShadowMap;
            d["selfShadow"] = m.SelfShadow;
            d["vertexColor"] = m.VertexColor;
            d["primitiveType"] = m.PrimitiveType.ToString();
            d["edgeColor"] = JsonCodec.V4ToArray(m.EdgeColor);
            d["edgeSize"] = JsonCodec.SanitizeFloat(m.EdgeSize);
            d["memo"] = m.Memo ?? "";

            if (detail == "full")
            {
                d["faceStartIndex"] = (idx >= 0 && idx < map.MaterialFaceStart.Length) ? map.MaterialFaceStart[idx] : 0;
                var verts = new HashSet<IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
                if (m.Faces != null)
                {
                    for (int fi = 0; fi < m.Faces.Count; fi++)
                    {
                        var f = m.Faces[fi];
                        if (f == null) continue;
                        if (f.Vertex1 != null) verts.Add(f.Vertex1);
                        if (f.Vertex2 != null) verts.Add(f.Vertex2);
                        if (f.Vertex3 != null) verts.Add(f.Vertex3);
                    }
                }
                d["uniqueVertexCount"] = verts.Count;
            }

            return d;
        }

        private static void ApplyMaterialProps(IPXMaterial m, JsonArgs args)
        {
            if (args.Has("name")) m.Name = args.GetString("name", m.Name);
            if (args.ContainsKey("nameE")) m.NameE = args.GetString("nameE", "") ?? "";
            if (args.Has("diffuse")) m.Diffuse = args.GetV4("diffuse", m.Diffuse);
            if (args.Has("alpha"))
            {
                var diff = m.Diffuse ?? new V4(1f, 1f, 1f, 1f);
                m.Diffuse = new V4(diff.X, diff.Y, diff.Z, args.GetFloat("alpha", diff.W));
            }
            if (args.Has("specular")) m.Specular = args.GetV3("specular", m.Specular);
            if (args.Has("power")) m.Power = args.GetFloat("power", m.Power);
            if (args.Has("ambient")) m.Ambient = args.GetV3("ambient", m.Ambient);
            if (args.Has("bothDraw")) m.BothDraw = args.GetBool("bothDraw", m.BothDraw);
            if (args.Has("shadow")) m.Shadow = args.GetBool("shadow", m.Shadow);
            if (args.Has("selfShadowMap")) m.SelfShadowMap = args.GetBool("selfShadowMap", m.SelfShadowMap);
            if (args.Has("selfShadow")) m.SelfShadow = args.GetBool("selfShadow", m.SelfShadow);
            if (args.Has("vertexColor")) m.VertexColor = args.GetBool("vertexColor", m.VertexColor);
            if (args.Has("primitiveType")) m.PrimitiveType = ParsePrimitiveType(args.GetRaw("primitiveType"));
            if (args.Has("edge")) m.Edge = args.GetBool("edge", m.Edge);
            if (args.Has("edgeColor")) m.EdgeColor = args.GetV4("edgeColor", m.EdgeColor);
            if (args.Has("edgeSize")) m.EdgeSize = args.GetFloat("edgeSize", m.EdgeSize);
            if (args.ContainsKey("tex")) m.Tex = args.GetString("tex", "") ?? "";
            if (args.ContainsKey("sphere")) m.Sphere = args.GetString("sphere", "") ?? "";
            if (args.Has("sphereMode")) m.SphereMode = ParseSphereType(args.GetRaw("sphereMode"));
            if (args.ContainsKey("toon")) m.Toon = args.GetString("toon", "") ?? "";
            if (args.ContainsKey("memo")) m.Memo = args.GetString("memo", "") ?? "";
        }

        private static IPXMaterial CloneMaterialProperties(BridgeContext ctx, IPXMaterial src)
        {
            var dst = ctx.Builder.Material();
            dst.Name = src.Name ?? "";
            dst.NameE = src.NameE ?? "";
            dst.Diffuse = src.Diffuse != null ? new V4(src.Diffuse.X, src.Diffuse.Y, src.Diffuse.Z, src.Diffuse.W) : new V4(1, 1, 1, 1);
            dst.Specular = src.Specular != null ? new V3(src.Specular.X, src.Specular.Y, src.Specular.Z) : new V3(0, 0, 0);
            dst.Power = src.Power;
            dst.Ambient = src.Ambient != null ? new V3(src.Ambient.X, src.Ambient.Y, src.Ambient.Z) : new V3(0.5f, 0.5f, 0.5f);
            dst.BothDraw = src.BothDraw;
            dst.Shadow = src.Shadow;
            dst.SelfShadowMap = src.SelfShadowMap;
            dst.SelfShadow = src.SelfShadow;
            dst.VertexColor = src.VertexColor;
            dst.PrimitiveType = src.PrimitiveType;
            dst.Edge = src.Edge;
            dst.EdgeColor = src.EdgeColor != null ? new V4(src.EdgeColor.X, src.EdgeColor.Y, src.EdgeColor.Z, src.EdgeColor.W) : new V4(0, 0, 0, 1);
            dst.EdgeSize = src.EdgeSize;
            dst.Tex = src.Tex ?? "";
            dst.Sphere = src.Sphere ?? "";
            dst.SphereMode = src.SphereMode;
            dst.Toon = src.Toon ?? "";
            dst.Memo = src.Memo ?? "";
            return dst;
        }

        private static void RemapMergedMaterials(IPXPmx pmx, HashSet<IPXMaterial> absorbed, IPXMaterial target)
        {
            for (int mi = 0; mi < pmx.Morph.Count; mi++)
            {
                var m = pmx.Morph[mi];
                if (!m.IsMaterial) continue;
                for (int oi = 0; oi < m.Offsets.Count; oi++)
                {
                    var off = m.Offsets[oi] as IPXMaterialMorphOffset;
                    if (off != null && off.Material != null && absorbed.Contains(off.Material))
                        off.Material = target;
                }
            }
            for (int si = 0; si < pmx.SoftBody.Count; si++)
            {
                var sb = pmx.SoftBody[si];
                if (sb.Material != null && absorbed.Contains(sb.Material))
                    sb.Material = target;
            }
        }

        private static bool MaterialsEquivalent(IPXMaterial a, IPXMaterial b, float tol, bool ignoreName, bool ignoreMemo)
        {
            if (!ignoreName && !string.Equals(a.Name ?? "", b.Name ?? "", StringComparison.Ordinal)) return false;
            if (!ignoreMemo && !string.Equals(a.Memo ?? "", b.Memo ?? "", StringComparison.Ordinal)) return false;
            if (a.BothDraw != b.BothDraw || a.Shadow != b.Shadow || a.SelfShadowMap != b.SelfShadowMap ||
                a.SelfShadow != b.SelfShadow || a.VertexColor != b.VertexColor ||
                a.PrimitiveType != b.PrimitiveType || a.Edge != b.Edge || a.SphereMode != b.SphereMode)
                return false;
            if (!string.Equals(a.Tex ?? "", b.Tex ?? "", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(a.Sphere ?? "", b.Sphere ?? "", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(a.Toon ?? "", b.Toon ?? "", StringComparison.OrdinalIgnoreCase)) return false;
            if (Math.Abs(a.Power - b.Power) > tol) return false;
            if (Math.Abs(a.EdgeSize - b.EdgeSize) > tol) return false;
            if (!V4Close(a.Diffuse, b.Diffuse, tol)) return false;
            if (!V3Close(a.Specular, b.Specular, tol)) return false;
            if (!V3Close(a.Ambient, b.Ambient, tol)) return false;
            if (!V4Close(a.EdgeColor, b.EdgeColor, tol)) return false;
            return true;
        }

        private static int ResolveMaterialArg(PmxIndexMap map, JsonArgs args)
        {
            object key = args.Has("material") ? args.GetRaw("material")
                : (args.Has("index") ? args.GetRaw("index") : args.GetRaw("name"));
            return map.ResolveMaterial(key);
        }

        private static int[] ResolveMaterialIndicesArg(PmxIndexMap map, JsonArgs args, bool allowAllFallback)
        {
            var rawList = args.GetList("materials") ?? args.GetList("indices");
            if (rawList != null && rawList.Count > 0)
            {
                var set = new HashSet<int>();
                var res = new List<int>(rawList.Count);
                for (int i = 0; i < rawList.Count; i++)
                {
                    int idx = map.ResolveMaterial(rawList[i]);
                    if (set.Add(idx)) res.Add(idx);
                }
                return res.ToArray();
            }
            if (args.Has("material") || args.Has("index") || args.Has("name"))
                return new[] { ResolveMaterialArg(map, args) };
            if (allowAllFallback)
            {
                var all = new int[map.Pmx.Material.Count];
                for (int i = 0; i < all.Length; i++) all[i] = i;
                return all;
            }
            throw new BridgeException("INVALID_PARAMS", "Provide 'material', 'materials', or 'index'.");
        }

        private static SphereType ParseSphereType(object raw)
        {
            if (raw == null) return SphereType.None;
            if (JsonCodec.TryToInt(raw, out int n))
            {
                if (n >= 0 && n <= 3) return (SphereType)n;
            }
            string s = raw.ToString().Trim().ToLowerInvariant();
            switch (s)
            {
                case "none": case "0": return SphereType.None;
                case "mul": case "multiply": case "sph": case "1": return SphereType.Mul;
                case "add": case "spa": case "2": return SphereType.Add;
                case "subtex": case "sub": case "3": return SphereType.SubTex;
                default:
                    throw new BridgeException("INVALID_PARAMS", "Invalid sphereMode '" + raw + "'. Expected none|mul|add|subtex.");
            }
        }

        private static PrimitiveType ParsePrimitiveType(object raw)
        {
            if (raw == null) return PrimitiveType.Tri;
            if (JsonCodec.TryToInt(raw, out int n) && n >= 0 && n <= 2)
                return (PrimitiveType)n;
            string s = raw.ToString().Trim().ToLowerInvariant();
            switch (s)
            {
                case "tri": case "triangle": return PrimitiveType.Tri;
                case "point": return PrimitiveType.Point;
                case "line": return PrimitiveType.Line;
                default:
                    throw new BridgeException("INVALID_PARAMS", "Invalid primitiveType '" + raw + "'. Expected Tri|Point|Line.");
            }
        }

        // =====================================================================
        // Shared List & Math Utilities (reused across handlers)
        // =====================================================================

        internal static void ValidateRange(int index, int count, string kind)
        {
            if (index < 0 || index >= count)
                throw new BridgeException("OUT_OF_RANGE", kind + " index " + index + " out of range [0.." + (count - 1) + "].");
        }

        internal static void MoveListItem<T>(IList<T> list, int fromIdx, int toIdx, string kind)
        {
            ValidateRange(fromIdx, list.Count, kind);
            if (toIdx < 0) toIdx = 0;
            if (toIdx >= list.Count) toIdx = list.Count - 1;
            if (fromIdx == toIdx) return;
            T item = list[fromIdx];
            list.RemoveAt(fromIdx);
            list.Insert(toIdx, item);
        }

        internal static void ReorderListByPermutation<T>(IList<T> list, int[] order, string kind)
        {
            if (order == null || order.Length != list.Count)
                throw new BridgeException("INVALID_PARAMS", "Parameter 'order' must contain exactly " + list.Count + " unique " + kind + " indices.");
            var seen = new bool[list.Count];
            var reordered = new List<T>(list.Count);
            for (int i = 0; i < order.Length; i++)
            {
                int idx = order[i];
                if (idx < 0 || idx >= list.Count || seen[idx])
                    throw new BridgeException("INVALID_PARAMS", "Parameter 'order' is not a valid permutation of [0.." + (list.Count - 1) + "].");
                seen[idx] = true;
                reordered.Add(list[idx]);
            }
            list.Clear();
            for (int i = 0; i < reordered.Count; i++)
                list.Add(reordered[i]);
        }

        private static double ComputeFaceArea(V3 p1, V3 p2, V3 p3)
        {
            if (p1 == null || p2 == null || p3 == null) return 0.0;
            double e1x = p2.X - p1.X, e1y = p2.Y - p1.Y, e1z = p2.Z - p1.Z;
            double e2x = p3.X - p1.X, e2y = p3.Y - p1.Y, e2z = p3.Z - p1.Z;
            double cx = e1y * e2z - e1z * e2y;
            double cy = e1z * e2x - e1x * e2z;
            double cz = e1x * e2y - e1y * e2x;
            return 0.5 * Math.Sqrt(cx * cx + cy * cy + cz * cz);
        }

        private static bool V3Close(V3 a, V3 b, float tol)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null) return false;
            return Math.Abs(a.X - b.X) <= tol && Math.Abs(a.Y - b.Y) <= tol && Math.Abs(a.Z - b.Z) <= tol;
        }

        private static bool V4Close(V4 a, V4 b, float tol)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null) return false;
            return Math.Abs(a.X - b.X) <= tol && Math.Abs(a.Y - b.Y) <= tol &&
                   Math.Abs(a.Z - b.Z) <= tol && Math.Abs(a.W - b.W) <= tol;
        }

        private static float SanitizeFinite(float v) => (float.IsNaN(v) || float.IsInfinity(v)) ? 0f : v;

        private static bool IsFinite(V3 v) =>
            !float.IsNaN(v.X) && !float.IsInfinity(v.X) &&
            !float.IsNaN(v.Y) && !float.IsInfinity(v.Y) &&
            !float.IsNaN(v.Z) && !float.IsInfinity(v.Z);

        private static void AssignVertexMat(int[] vertexMat, int vi, int mi)
        {
            if (vi < 0) return;
            if (vertexMat[vi] == -1) vertexMat[vi] = mi;
            else if (vertexMat[vi] != mi) vertexMat[vi] = -2; // shared across materials
        }

        private static int Find(int[] parent, int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }

        private static void Union(int[] parent, int a, int b)
        {
            int ra = Find(parent, a);
            int rb = Find(parent, b);
            if (ra != rb)
            {
                if (ra < rb) parent[rb] = ra;
                else parent[ra] = rb;
            }
        }

        private struct CellKey : IEquatable<CellKey>
        {
            public readonly int X, Y, Z;
            public CellKey(int x, int y, int z) { X = x; Y = y; Z = z; }
            public bool Equals(CellKey other) => X == other.X && Y == other.Y && Z == other.Z;
            public override bool Equals(object obj) => obj is CellKey other && Equals(other);
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = X * 73856093;
                    h ^= Y * 19349663;
                    h ^= Z * 83492791;
                    return h;
                }
            }
        }

        private struct FaceKey : IEquatable<FaceKey>
        {
            public readonly int A, B, C;
            public FaceKey(int a, int b, int c) { A = a; B = b; C = c; }
            public bool Equals(FaceKey other) => A == other.A && B == other.B && C == other.C;
            public override bool Equals(object obj) => obj is FaceKey other && Equals(other);
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = A;
                    h = (h * 397) ^ B;
                    h = (h * 397) ^ C;
                    return h;
                }
            }
        }

        private static FaceKey MakeFaceKey(int a, int b, int c, bool ignoreWinding)
        {
            if (ignoreWinding)
            {
                if (a > b) { int t = a; a = b; b = t; }
                if (b > c) { int t = b; b = c; c = t; }
                if (a > b) { int t = a; a = b; b = t; }
                return new FaceKey(a, b, c);
            }
            // Cyclic canonical rotation (preserves winding)
            if (a <= b && a <= c) return new FaceKey(a, b, c);
            if (b <= a && b <= c) return new FaceKey(b, c, a);
            return new FaceKey(c, a, b);
        }
    }
}
