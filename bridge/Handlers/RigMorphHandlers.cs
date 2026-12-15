using System;
using System.Collections.Generic;
using System.Text;
using PEPlugin.Pmd;
using PEPlugin.Pmx;
using PEPlugin.SDX;
using PmxAgentBridge.Core;
using PmxAgentBridge.Server;

namespace PmxAgentBridge.Handlers
{
    public sealed class RigMorphHandlers : IOperationHandler
    {
        private const float Deg2Rad = (float)(Math.PI / 180.0);
        private const float Rad2Deg = (float)(180.0 / Math.PI);

        public string[] Domains => new[] { "bone", "morph", "display" };

        public object Handle(string domain, string action, BridgeContext ctx, JsonArgs args)
        {
            switch (domain)
            {
                case "bone":
                    return HandleBone(action, ctx, args);
                case "morph":
                    return HandleMorph(action, ctx, args);
                case "display":
                    return HandleDisplay(action, ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_DOMAIN", "RigMorphHandlers does not handle domain '" + domain + "'.");
            }
        }

        // =====================================================================
        // DOMAIN: bone
        // =====================================================================

        private object HandleBone(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "list": return BoneList(ctx, args);
                case "get": return BoneGet(ctx, args);
                case "tree": return BoneTree(ctx, args);
                case "create": return BoneCreate(ctx, args);
                case "update": return BoneUpdate(ctx, args);
                case "delete": return BoneDelete(ctx, args);
                case "reorder": return BoneReorder(ctx, args);
                case "sort_by_level": return BoneSortByLevel(ctx, args);
                case "reparent": return BoneReparent(ctx, args);
                case "set_ik": return BoneSetIk(ctx, args);
                case "add_ik_link": return BoneAddIkLink(ctx, args);
                case "remove_ik_link": return BoneRemoveIkLink(ctx, args);
                case "merge": return BoneMerge(ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'bone." + action + "'.");
            }
        }

        private object BoneList(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            string detail = ctx.Fold.Detail;

            string filter = args.GetString("filter", null);
            bool? hasIK = args.GetNullableBool("hasIK");
            bool? afterPhysics = args.GetNullableBool("isAfterPhysics") ?? args.GetNullableBool("afterPhysics");
            bool hasParentFilter = args.Has("parent");
            int? parentIdxFilter = hasParentFilter
                ? (int?)((JsonCodec.TryToInt(args.GetRaw("parent"), out int pi) && pi < 0) ? -1 : map.ResolveBone(args.GetRaw("parent")))
                : null;

            if (string.IsNullOrEmpty(filter) && !hasIK.HasValue && !afterPhysics.HasValue && !hasParentFilter)
            {
                return ResponseShaper.Paginate(
                    pmx.Bone,
                    ctx.Fold,
                    (b, idx) => SerializeBone(b, idx, map, detail),
                    "bone");
            }

            var filtered = new List<KeyValuePair<int, IPXBone>>();
            for (int i = 0; i < pmx.Bone.Count; i++)
            {
                var b = pmx.Bone[i];
                if (!string.IsNullOrEmpty(filter))
                {
                    bool match = (b.Name != null && b.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                 (b.NameE != null && b.NameE.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!match) continue;
                }
                if (hasIK.HasValue && b.IsIK != hasIK.Value) continue;
                if (afterPhysics.HasValue && b.IsAfterPhysics != afterPhysics.Value) continue;
                if (parentIdxFilter.HasValue && map.IndexOf(b.Parent) != parentIdxFilter.Value) continue;
                filtered.Add(new KeyValuePair<int, IPXBone>(i, b));
            }

            return ResponseShaper.PaginateIndexed(
                filtered,
                ctx.Fold,
                (b, idx) => SerializeBone(b, idx, map, detail),
                "bone");
        }

        private object BoneGet(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveBoneArg(map, args);
            string detail = args.Has("detail") ? ctx.Fold.Detail : "full";
            var row = SerializeBone(pmx.Bone[idx], idx, map, detail);
            if (ctx.Fold.Fields != null && ctx.Fold.Fields.Length > 0)
                row = ResponseShaper.Project(row, ctx.Fold.Fields);
            return row;
        }

        private object BoneTree(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int count = pmx.Bone.Count;

            string format = (args.GetString("format", "outline") ?? "outline").Trim().ToLowerInvariant();
            int maxDepth = args.GetInt("maxDepth", int.MaxValue);
            bool includeFlags = args.GetBool("includeFlags", true);
            string filter = args.GetString("filter", null);

            var children = new List<int>[count];
            for (int i = 0; i < count; i++) children[i] = new List<int>();

            var roots = new List<int>();
            for (int i = 0; i < count; i++)
            {
                int pi = map.IndexOf(pmx.Bone[i].Parent);
                if (pi >= 0 && pi != i)
                    children[pi].Add(i);
                else
                    roots.Add(i);
            }

            if (args.Has("rootBone"))
            {
                int rootIdx = map.ResolveBone(args.GetRaw("rootBone"));
                roots = new List<int> { rootIdx };
            }

            HashSet<int> visibleSet = null;
            if (!string.IsNullOrEmpty(filter))
            {
                visibleSet = new HashSet<int>();
                for (int i = 0; i < count; i++)
                {
                    var b = pmx.Bone[i];
                    bool match = (b.Name != null && b.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                 (b.NameE != null && b.NameE.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (match)
                    {
                        int cur = i;
                        int guard = 0;
                        while (cur >= 0 && guard++ < count && visibleSet.Add(cur))
                        {
                            cur = map.IndexOf(pmx.Bone[cur].Parent);
                        }
                    }
                }
            }

            if (format == "tree")
            {
                var visited = new HashSet<int>();
                var treeNodes = new List<object>();
                for (int i = 0; i < roots.Count; i++)
                {
                    if (visibleSet != null && !visibleSet.Contains(roots[i])) continue;
                    treeNodes.Add(BuildBoneTreeNode(pmx, children, roots[i], 0, maxDepth, includeFlags, visibleSet, visited));
                }
                return new Dictionary<string, object>
                {
                    ["format"] = "tree",
                    ["totalBones"] = count,
                    ["rootCount"] = treeNodes.Count,
                    ["roots"] = treeNodes
                };
            }

            var sb = new StringBuilder();
            var visitedOut = new HashSet<int>();
            int lines = 0;
            for (int i = 0; i < roots.Count; i++)
            {
                if (visibleSet != null && !visibleSet.Contains(roots[i])) continue;
                AppendBoneOutline(pmx, children, roots[i], 0, maxDepth, includeFlags, visibleSet, visitedOut, sb, ref lines);
            }

            return new Dictionary<string, object>
            {
                ["format"] = "outline",
                ["totalBones"] = count,
                ["displayedBones"] = lines,
                ["outline"] = sb.ToString().TrimEnd()
            };
        }

        private object BoneCreate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var b = ctx.Builder.Bone();

            b.Name = args.RequireString("name");
            b.NameE = args.GetString("nameE", "") ?? "";
            b.Position = args.GetV3("position", new V3(0f, 0f, 0f));
            b.Level = args.GetInt("level", 0);
            b.IsRotation = true;
            b.IsTranslation = false;
            b.Visible = true;
            b.Controllable = true;
            b.ToOffset = new V3(0f, 1f, 0f);

            ApplyBoneProps(b, map, args, isCreate: true);

            int idx;
            int? insertAt = args.GetNullableInt("insertAt");
            if (insertAt.HasValue && insertAt.Value >= 0 && insertAt.Value <= pmx.Bone.Count)
            {
                pmx.Bone.Insert(insertAt.Value, b);
                idx = insertAt.Value;
            }
            else
            {
                pmx.Bone.Add(b);
                idx = pmx.Bone.Count - 1;
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Bone, ModelRefreshKind.All);

            var afterMap = PmxIndexMap.Build(pmx);
            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["bone"] = SerializeBone(b, idx, afterMap, "standard"),
                ["totalBones"] = pmx.Bone.Count
            };
        }

        private object BoneUpdate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveBoneArg(map, args);
            var b = pmx.Bone[idx];

            ApplyBoneProps(b, map, args, isCreate: false);

            ctx.CommitPmx(pmx, PmxUpdateObject.Bone, new[] { idx }, UpdateObject.Bone, ModelRefreshKind.Bone);

            var afterMap = PmxIndexMap.Build(pmx);
            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["bone"] = SerializeBone(b, idx, afterMap, "standard")
            };
        }

        private object BoneDelete(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var targetIndices = ResolveBoneIndicesArg(map, args);
            if (targetIndices.Length == 0)
                throw new BridgeException("INVALID_PARAMS", "Provide 'bone' or 'bones' to delete.");

            var toDelete = new HashSet<IPXBone>(ReferenceEqualityComparer<IPXBone>.Instance);
            for (int i = 0; i < targetIndices.Length; i++)
                toDelete.Add(pmx.Bone[targetIndices[i]]);

            IPXBone explicitRemap = null;
            bool hasExplicitRemap = args.ContainsKey("remapTo");
            if (hasExplicitRemap)
            {
                explicitRemap = MeshHandlers.ResolveNullableBone(map, args.GetRaw("remapTo"));
                if (explicitRemap != null && toDelete.Contains(explicitRemap))
                    throw new BridgeException("INVALID_PARAMS", "remapTo bone cannot be one of the bones being deleted.");
            }

            // Build per-deleted-bone remap target (explicit remapTo or nearest surviving ancestor)
            var remap = new Dictionary<IPXBone, IPXBone>(ReferenceEqualityComparer<IPXBone>.Instance);
            foreach (var db in toDelete)
            {
                if (hasExplicitRemap)
                {
                    remap[db] = explicitRemap;
                }
                else
                {
                    var cur = db.Parent;
                    var visited = new HashSet<IPXBone>(ReferenceEqualityComparer<IPXBone>.Instance) { db };
                    while (cur != null && toDelete.Contains(cur) && visited.Add(cur))
                        cur = cur.Parent;
                    remap[db] = (cur != null && !toDelete.Contains(cur)) ? cur : null;
                }
            }

            int remappedVertices, reparentedChildren, removedIkLinks, removedMorphOffsets, removedDisplayItems, updatedBodies;
            DeleteBonesCascade(pmx, toDelete, remap,
                out remappedVertices, out reparentedChildren, out removedIkLinks,
                out removedMorphOffsets, out removedDisplayItems, out updatedBodies);

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["deletedBones"] = toDelete.Count,
                ["remappedVertices"] = remappedVertices,
                ["reparentedChildren"] = reparentedChildren,
                ["removedIkLinks"] = removedIkLinks,
                ["removedMorphOffsets"] = removedMorphOffsets,
                ["removedDisplayItems"] = removedDisplayItems,
                ["updatedBodies"] = updatedBodies,
                ["remainingBones"] = pmx.Bone.Count
            };
        }

        private object BoneReorder(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);

            if (args.Has("order"))
            {
                MeshHandlers.ReorderListByPermutation(pmx.Bone, args.GetIntArray("order"), "bone");
            }
            else
            {
                int fromIdx = args.Has("from")
                    ? map.ResolveBone(args.GetRaw("from"))
                    : ResolveBoneArg(map, args);
                int toIdx = args.Has("toIndex")
                    ? args.RequireInt("toIndex")
                    : (args.Has("to") ? args.RequireInt("to") : args.RequireInt("targetIndex"));
                MeshHandlers.MoveListItem(pmx.Bone, fromIdx, toIdx, "bone");
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Bone, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["reordered"] = true,
                ["totalBones"] = pmx.Bone.Count
            };
        }

        private object BoneSortByLevel(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int n = pmx.Bone.Count;
            if (n <= 1)
            {
                return new Dictionary<string, object>
                {
                    ["sorted"] = true,
                    ["movedBones"] = 0,
                    ["totalBones"] = n
                };
            }

            // Build dependency graph (Parent, AppendParent within same or earlier physics/level bucket)
            var deps = new List<int>[n];
            var dependents = new List<int>[n];
            var inDegree = new int[n];
            for (int i = 0; i < n; i++)
            {
                deps[i] = new List<int>();
                dependents[i] = new List<int>();
            }

            for (int i = 0; i < n; i++)
            {
                var b = pmx.Bone[i];
                AddBoneDepIfValid(i, map.IndexOf(b.Parent), pmx, deps, dependents, inDegree);
                if (b.IsAppendRotation || b.IsAppendTranslation)
                    AddBoneDepIfValid(i, map.IndexOf(b.AppendParent), pmx, deps, dependents, inDegree);
            }

            // Kahn's topological sort prioritizing (IsAfterPhysics, Level, originalIndex)
            var ready = new List<int>();
            for (int i = 0; i < n; i++)
            {
                if (inDegree[i] == 0) ready.Add(i);
            }

            var ordered = new List<IPXBone>(n);
            var placed = new bool[n];

            Comparison<int> cmp = (a, b) =>
            {
                var ba = pmx.Bone[a];
                var bb = pmx.Bone[b];
                int p = ba.IsAfterPhysics.CompareTo(bb.IsAfterPhysics);
                if (p != 0) return p;
                int l = ba.Level.CompareTo(bb.Level);
                if (l != 0) return l;
                return a.CompareTo(b);
            };

            while (ready.Count > 0)
            {
                ready.Sort(cmp);
                int cur = ready[0];
                ready.RemoveAt(0);
                if (placed[cur]) continue;
                placed[cur] = true;
                ordered.Add(pmx.Bone[cur]);

                for (int k = 0; k < dependents[cur].Count; k++)
                {
                    int next = dependents[cur][k];
                    inDegree[next]--;
                    if (inDegree[next] == 0 && !placed[next])
                        ready.Add(next);
                }
            }

            // Any remaining cyclic bones appended sorted by (IsAfterPhysics, Level, originalIndex)
            if (ordered.Count < n)
            {
                var rem = new List<int>();
                for (int i = 0; i < n; i++) if (!placed[i]) rem.Add(i);
                rem.Sort(cmp);
                for (int i = 0; i < rem.Count; i++) ordered.Add(pmx.Bone[rem[i]]);
            }

            int moved = 0;
            for (int i = 0; i < n; i++)
            {
                if (!ReferenceEquals(pmx.Bone[i], ordered[i])) moved++;
            }

            if (moved > 0)
            {
                pmx.Bone.Clear();
                for (int i = 0; i < n; i++) pmx.Bone.Add(ordered[i]);
                ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Bone, ModelRefreshKind.All);
            }

            return new Dictionary<string, object>
            {
                ["sorted"] = true,
                ["movedBones"] = moved,
                ["totalBones"] = n
            };
        }

        private object BoneReparent(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var targetIndices = ResolveBoneIndicesArg(map, args);
            if (targetIndices.Length == 0)
                throw new BridgeException("INVALID_PARAMS", "Provide 'bone' or 'bones' to reparent.");

            if (!args.ContainsKey("parent"))
                throw new BridgeException("INVALID_PARAMS", "Missing required parameter 'parent'.");

            IPXBone newParent = MeshHandlers.ResolveNullableBone(map, args.GetRaw("parent"));

            for (int i = 0; i < targetIndices.Length; i++)
            {
                var b = pmx.Bone[targetIndices[i]];
                if (newParent != null && WouldCreateBoneCycle(b, newParent))
                    throw new BridgeException("INVALID_PARAMS", "Reparenting bone '" + b.Name + "' to '" + newParent.Name + "' would create a hierarchy cycle.");
                b.Parent = newParent;
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.Bone, targetIndices, UpdateObject.Bone, ModelRefreshKind.Bone);

            return new Dictionary<string, object>
            {
                ["updated"] = targetIndices.Length,
                ["indices"] = targetIndices,
                ["parent"] = map.IndexOf(newParent),
                ["parentName"] = newParent != null ? newParent.Name : null
            };
        }

        private object BoneSetIk(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveBoneArg(map, args);
            var b = pmx.Bone[idx];

            bool enabled = args.GetBool("enabled", true);
            b.IsIK = enabled;

            if (b.IK != null)
            {
                if (args.ContainsKey("target"))
                    b.IK.Target = MeshHandlers.ResolveNullableBone(map, args.GetRaw("target"));
                if (args.Has("loopCount"))
                    b.IK.LoopCount = Math.Max(0, args.GetInt("loopCount", 40));
                if (args.Has("angleLimitDeg"))
                    b.IK.Angle = args.GetFloat("angleLimitDeg", 114.59f) * Deg2Rad;
                else if (args.Has("angle"))
                    b.IK.Angle = args.GetFloat("angle", b.IK.Angle);

                if (args.Has("links"))
                {
                    var linksArgs = args.GetArgsList("links");
                    b.IK.Links.Clear();
                    if (linksArgs != null)
                    {
                        for (int i = 0; i < linksArgs.Count; i++)
                        {
                            var la = linksArgs[i];
                            var linkBone = map.ResolveBoneObj(la.Has("bone") ? la.GetRaw("bone") : la.GetRaw("linkBone"));
                            var link = BuildIkLink(ctx, linkBone, la);
                            b.IK.Links.Add(link);
                        }
                    }
                }
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.Bone, new[] { idx }, UpdateObject.Bone, ModelRefreshKind.Bone);

            var afterMap = PmxIndexMap.Build(pmx);
            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["bone"] = SerializeBone(b, idx, afterMap, "full")
            };
        }

        private object BoneAddIkLink(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveBoneArg(map, args);
            var b = pmx.Bone[idx];
            if (b.IK == null)
                throw new BridgeException("INVALID_STATE", "Bone '" + b.Name + "' does not have an IK container.");

            object linkKey = args.Has("linkBone") ? args.GetRaw("linkBone") : args.GetRaw("target");
            var linkBone = map.ResolveBoneObj(linkKey);
            var link = BuildIkLink(ctx, linkBone, args);

            int? insertAt = args.GetNullableInt("insertAt");
            int linkIndex;
            if (insertAt.HasValue && insertAt.Value >= 0 && insertAt.Value <= b.IK.Links.Count)
            {
                b.IK.Links.Insert(insertAt.Value, link);
                linkIndex = insertAt.Value;
            }
            else
            {
                b.IK.Links.Add(link);
                linkIndex = b.IK.Links.Count - 1;
            }

            if (!b.IsIK && args.GetBool("enableIk", true))
                b.IsIK = true;

            ctx.CommitPmx(pmx, PmxUpdateObject.Bone, new[] { idx }, UpdateObject.Bone, ModelRefreshKind.Bone);

            return new Dictionary<string, object>
            {
                ["boneIndex"] = idx,
                ["linkIndex"] = linkIndex,
                ["linkCount"] = b.IK.Links.Count
            };
        }

        private object BoneRemoveIkLink(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveBoneArg(map, args);
            var b = pmx.Bone[idx];
            if (b.IK == null)
                throw new BridgeException("INVALID_STATE", "Bone '" + b.Name + "' does not have an IK container.");

            int removed = 0;
            if (args.Has("linkIndex"))
            {
                int li = args.RequireInt("linkIndex");
                MeshHandlers.ValidateRange(li, b.IK.Links.Count, "IK link");
                b.IK.Links.RemoveAt(li);
                removed = 1;
            }
            else if (args.Has("linkBone"))
            {
                var targetLinkBone = map.ResolveBoneObj(args.GetRaw("linkBone"));
                for (int i = b.IK.Links.Count - 1; i >= 0; i--)
                {
                    if (ReferenceEquals(b.IK.Links[i]?.Bone, targetLinkBone))
                    {
                        b.IK.Links.RemoveAt(i);
                        removed++;
                    }
                }
            }
            else
            {
                throw new BridgeException("INVALID_PARAMS", "Provide 'linkIndex' or 'linkBone'.");
            }

            if (removed > 0)
                ctx.CommitPmx(pmx, PmxUpdateObject.Bone, new[] { idx }, UpdateObject.Bone, ModelRefreshKind.Bone);

            return new Dictionary<string, object>
            {
                ["boneIndex"] = idx,
                ["removed"] = removed,
                ["remainingLinks"] = b.IK.Links.Count
            };
        }

        private object BoneMerge(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);

            int targetIdx = map.ResolveBone(args.GetRaw("target"));
            var targetBone = pmx.Bone[targetIdx];

            var toDelete = new HashSet<IPXBone>(ReferenceEqualityComparer<IPXBone>.Instance);
            var rawSources = args.GetList("sources");
            if (rawSources != null && rawSources.Count > 0)
            {
                for (int i = 0; i < rawSources.Count; i++)
                {
                    var sb = map.ResolveBoneObj(rawSources[i]);
                    if (!ReferenceEquals(sb, targetBone))
                        toDelete.Add(sb);
                }
            }
            else
            {
                var sb = map.ResolveBoneObj(args.GetRaw("source"));
                if (ReferenceEquals(sb, targetBone))
                    throw new BridgeException("INVALID_PARAMS", "Source bone and target bone cannot be the same.");
                toDelete.Add(sb);
            }

            if (toDelete.Count == 0)
                throw new BridgeException("INVALID_PARAMS", "No distinct source bones specified to merge.");

            // If targetBone is a descendant of a deleted bone, lift targetBone's parent to nearest surviving ancestor first
            if (targetBone.Parent != null && toDelete.Contains(targetBone.Parent))
            {
                var cur = targetBone.Parent;
                var visited = new HashSet<IPXBone>(ReferenceEqualityComparer<IPXBone>.Instance) { targetBone };
                while (cur != null && toDelete.Contains(cur) && visited.Add(cur))
                    cur = cur.Parent;
                targetBone.Parent = (cur != null && !toDelete.Contains(cur)) ? cur : null;
            }

            var remap = new Dictionary<IPXBone, IPXBone>(ReferenceEqualityComparer<IPXBone>.Instance);
            foreach (var sb in toDelete) remap[sb] = targetBone;

            int remappedVertices, reparentedChildren, removedIkLinks, removedMorphOffsets, removedDisplayItems, updatedBodies;
            DeleteBonesCascade(pmx, toDelete, remap,
                out remappedVertices, out reparentedChildren, out removedIkLinks,
                out removedMorphOffsets, out removedDisplayItems, out updatedBodies);

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            var afterMap = PmxIndexMap.Build(pmx);
            return new Dictionary<string, object>
            {
                ["targetIndex"] = afterMap.IndexOf(targetBone),
                ["targetName"] = targetBone.Name,
                ["mergedBones"] = toDelete.Count,
                ["remappedVertices"] = remappedVertices,
                ["reparentedChildren"] = reparentedChildren,
                ["updatedBodies"] = updatedBodies,
                ["remainingBones"] = pmx.Bone.Count
            };
        }

        // =====================================================================
        // DOMAIN: morph
        // =====================================================================

        private object HandleMorph(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "list": return MorphList(ctx, args);
                case "get": return MorphGet(ctx, args);
                case "create": return MorphCreate(ctx, args);
                case "update": return MorphUpdate(ctx, args);
                case "delete": return MorphDelete(ctx, args);
                case "reorder": return MorphReorder(ctx, args);
                case "get_offsets": return MorphGetOffsets(ctx, args);
                case "add_offsets": return MorphAddOffsets(ctx, args);
                case "update_offsets": return MorphUpdateOffsets(ctx, args);
                case "remove_offsets": return MorphRemoveOffsets(ctx, args);
                case "merge": return MorphMerge(ctx, args);
                case "create_group": return MorphCreateGroup(ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'morph." + action + "'.");
            }
        }

        private object MorphList(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            string detail = ctx.Fold.Detail;

            int? panelFilter = args.Has("panel") ? (int?)ParseMorphPanel(args.GetRaw("panel")) : null;
            MorphKind? kindFilter = args.Has("kind") ? (MorphKind?)ParseMorphKind(args.GetRaw("kind")) : null;
            string filter = args.GetString("filter", null);

            if (!panelFilter.HasValue && !kindFilter.HasValue && string.IsNullOrEmpty(filter))
            {
                return ResponseShaper.Paginate(
                    pmx.Morph,
                    ctx.Fold,
                    (m, idx) => SerializeMorph(m, idx, map, detail),
                    "morph");
            }

            var filtered = new List<KeyValuePair<int, IPXMorph>>();
            for (int i = 0; i < pmx.Morph.Count; i++)
            {
                var m = pmx.Morph[i];
                if (panelFilter.HasValue && m.Panel != panelFilter.Value) continue;
                if (kindFilter.HasValue && m.Kind != kindFilter.Value) continue;
                if (!string.IsNullOrEmpty(filter))
                {
                    bool match = (m.Name != null && m.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                 (m.NameE != null && m.NameE.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!match) continue;
                }
                filtered.Add(new KeyValuePair<int, IPXMorph>(i, m));
            }

            return ResponseShaper.PaginateIndexed(
                filtered,
                ctx.Fold,
                (m, idx) => SerializeMorph(m, idx, map, detail),
                "morph");
        }

        private object MorphGet(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveMorphArg(map, args);
            string detail = args.Has("detail") ? ctx.Fold.Detail : "standard";
            var row = SerializeMorph(pmx.Morph[idx], idx, map, detail);
            if (ctx.Fold.Fields != null && ctx.Fold.Fields.Length > 0)
                row = ResponseShaper.Project(row, ctx.Fold.Fields);
            return row;
        }

        private object MorphCreate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var m = ctx.Builder.Morph();

            m.Name = args.RequireString("name");
            m.NameE = args.GetString("nameE", "") ?? "";
            m.Panel = args.Has("panel") ? ParseMorphPanel(args.GetRaw("panel")) : 4;
            m.Kind = ParseMorphKind(args.GetRaw("kind") ?? "vertex");

            var initOffsets = args.GetArgsList("offsets");
            if (initOffsets != null)
            {
                for (int i = 0; i < initOffsets.Count; i++)
                    m.Offsets.Add(CreateMorphOffset(ctx, map, m, initOffsets[i]));
            }

            int idx;
            int? insertAt = args.GetNullableInt("insertAt");
            if (insertAt.HasValue && insertAt.Value >= 0 && insertAt.Value <= pmx.Morph.Count)
            {
                pmx.Morph.Insert(insertAt.Value, m);
                idx = insertAt.Value;
            }
            else
            {
                pmx.Morph.Add(m);
                idx = pmx.Morph.Count - 1;
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Morph, ModelRefreshKind.All);

            var afterMap = PmxIndexMap.Build(pmx);
            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["morph"] = SerializeMorph(m, idx, afterMap, "compact"),
                ["totalMorphs"] = pmx.Morph.Count
            };
        }

        private object MorphUpdate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveMorphArg(map, args);
            var m = pmx.Morph[idx];

            if (args.Has("name")) m.Name = args.GetString("name", m.Name);
            if (args.ContainsKey("nameE")) m.NameE = args.GetString("nameE", "") ?? "";
            if (args.Has("panel")) m.Panel = ParseMorphPanel(args.GetRaw("panel"));

            ctx.CommitPmx(pmx, PmxUpdateObject.Morph, new[] { idx }, UpdateObject.Morph, ModelRefreshKind.None);

            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["morph"] = SerializeMorph(m, idx, map, "compact")
            };
        }

        private object MorphDelete(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var targetIndices = ResolveMorphIndicesArg(map, args);
            if (targetIndices.Length == 0)
                throw new BridgeException("INVALID_PARAMS", "Provide 'morph' or 'morphs' to delete.");

            var toDelete = new HashSet<IPXMorph>(ReferenceEqualityComparer<IPXMorph>.Instance);
            for (int i = 0; i < targetIndices.Length; i++)
                toDelete.Add(pmx.Morph[targetIndices[i]]);

            int removedGroupRefs, removedDisplayItems;
            DeleteMorphsCascade(pmx, toDelete, out removedGroupRefs, out removedDisplayItems);

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["deletedMorphs"] = toDelete.Count,
                ["removedGroupRefs"] = removedGroupRefs,
                ["removedDisplayItems"] = removedDisplayItems,
                ["remainingMorphs"] = pmx.Morph.Count
            };
        }

        private object MorphReorder(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);

            if (args.Has("order"))
            {
                MeshHandlers.ReorderListByPermutation(pmx.Morph, args.GetIntArray("order"), "morph");
            }
            else
            {
                int fromIdx = args.Has("from")
                    ? map.ResolveMorph(args.GetRaw("from"))
                    : ResolveMorphArg(map, args);
                int toIdx = args.Has("toIndex")
                    ? args.RequireInt("toIndex")
                    : (args.Has("to") ? args.RequireInt("to") : args.RequireInt("targetIndex"));
                MeshHandlers.MoveListItem(pmx.Morph, fromIdx, toIdx, "morph");
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Morph, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["reordered"] = true,
                ["totalMorphs"] = pmx.Morph.Count
            };
        }

        private object MorphGetOffsets(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveMorphArg(map, args);
            var m = pmx.Morph[idx];

            var paged = ResponseShaper.Paginate(
                m.Offsets,
                ctx.Fold,
                (off, oi) => SerializeMorphOffset(off, oi, m.Kind, map),
                "morph_offset");
            paged["morphIndex"] = idx;
            paged["morphName"] = m.Name ?? "";
            paged["kind"] = m.Kind.ToString();
            return paged;
        }

        private object MorphAddOffsets(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveMorphArg(map, args);
            var m = pmx.Morph[idx];

            var list = args.GetArgsList("offsets");
            if (list == null || list.Count == 0)
                throw new BridgeException("INVALID_PARAMS", "Parameter 'offsets' must be a non-empty array.");

            int startCount = m.Offsets.Count;
            for (int i = 0; i < list.Count; i++)
                m.Offsets.Add(CreateMorphOffset(ctx, map, m, list[i]));

            ctx.CommitPmx(pmx, PmxUpdateObject.Morph, new[] { idx }, UpdateObject.Morph, ModelRefreshKind.None);

            return new Dictionary<string, object>
            {
                ["morphIndex"] = idx,
                ["added"] = list.Count,
                ["startOffsetIndex"] = startCount,
                ["totalOffsets"] = m.Offsets.Count
            };
        }

        private object MorphUpdateOffsets(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveMorphArg(map, args);
            var m = pmx.Morph[idx];

            var list = args.GetArgsList("offsets");
            if (list == null || list.Count == 0)
                throw new BridgeException("INVALID_PARAMS", "Parameter 'offsets' must be a non-empty array.");

            int updated = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                int oi = item.Has("offsetIndex") ? item.RequireInt("offsetIndex") : item.RequireInt("index");
                MeshHandlers.ValidateRange(oi, m.Offsets.Count, "morph offset");
                ApplyMorphOffsetUpdate(m.Offsets[oi], m, map, item);
                updated++;
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.Morph, new[] { idx }, UpdateObject.Morph, ModelRefreshKind.None);

            return new Dictionary<string, object>
            {
                ["morphIndex"] = idx,
                ["updated"] = updated,
                ["totalOffsets"] = m.Offsets.Count
            };
        }

        private object MorphRemoveOffsets(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveMorphArg(map, args);
            var m = pmx.Morph[idx];

            int removed = 0;
            if (args.GetBool("clearAll", false))
            {
                removed = m.Offsets.Count;
                m.Offsets.Clear();
            }
            else
            {
                var indices = args.GetIntArray("indices");
                if (indices == null || indices.Length == 0)
                    throw new BridgeException("INVALID_PARAMS", "Provide 'indices' or 'clearAll: true'.");

                var unique = new List<int>(new HashSet<int>(indices));
                unique.Sort();
                for (int i = unique.Count - 1; i >= 0; i--)
                {
                    MeshHandlers.ValidateRange(unique[i], m.Offsets.Count, "morph offset");
                    m.Offsets.RemoveAt(unique[i]);
                    removed++;
                }
            }

            if (removed > 0)
                ctx.CommitPmx(pmx, PmxUpdateObject.Morph, new[] { idx }, UpdateObject.Morph, ModelRefreshKind.None);

            return new Dictionary<string, object>
            {
                ["morphIndex"] = idx,
                ["removed"] = removed,
                ["remainingOffsets"] = m.Offsets.Count
            };
        }

        private object MorphMerge(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);

            var rawMorphs = args.GetList("morphs") ?? args.GetList("indices");
            if (rawMorphs == null || rawMorphs.Count < 2)
                throw new BridgeException("INVALID_PARAMS", "Provide 'morphs' with at least 2 morphs to merge.");

            var sourceIndices = new List<int>();
            var seen = new HashSet<int>();
            for (int i = 0; i < rawMorphs.Count; i++)
            {
                int mi = map.ResolveMorph(rawMorphs[i]);
                if (seen.Add(mi)) sourceIndices.Add(mi);
            }
            if (sourceIndices.Count < 2)
                throw new BridgeException("INVALID_PARAMS", "At least 2 distinct morphs are required to merge.");

            int targetIdx = args.Has("target")
                ? map.ResolveMorph(args.GetRaw("target"))
                : sourceIndices[0];
            var target = pmx.Morph[targetIdx];
            float scale = args.GetFloat("scale", 1f);
            bool deleteSources = args.GetBool("deleteSources", true);

            for (int i = 0; i < sourceIndices.Count; i++)
            {
                if (pmx.Morph[sourceIndices[i]].Kind != target.Kind)
                    throw new BridgeException("INVALID_PARAMS", "All merged morphs must have the same MorphKind ('" + target.Kind + "').");
            }

            // Build lookup maps for additive accumulation on Vertex / UV / Bone / Group morphs
            var vMap = new Dictionary<IPXVertex, IPXVertexMorphOffset>(ReferenceEqualityComparer<IPXVertex>.Instance);
            var uvMap = new Dictionary<IPXVertex, IPXUVMorphOffset>(ReferenceEqualityComparer<IPXVertex>.Instance);
            var bMap = new Dictionary<IPXBone, IPXBoneMorphOffset>(ReferenceEqualityComparer<IPXBone>.Instance);
            var gMap = new Dictionary<IPXMorph, IPXGroupMorphOffset>(ReferenceEqualityComparer<IPXMorph>.Instance);

            for (int oi = 0; oi < target.Offsets.Count; oi++)
            {
                if (target.Offsets[oi] is IPXVertexMorphOffset vo && vo.Vertex != null) vMap[vo.Vertex] = vo;
                else if (target.Offsets[oi] is IPXUVMorphOffset uo && uo.Vertex != null) uvMap[uo.Vertex] = uo;
                else if (target.Offsets[oi] is IPXBoneMorphOffset bo && bo.Bone != null) bMap[bo.Bone] = bo;
                else if (target.Offsets[oi] is IPXGroupMorphOffset go && go.Morph != null) gMap[go.Morph] = go;
            }

            var absorbed = new HashSet<IPXMorph>(ReferenceEqualityComparer<IPXMorph>.Instance);
            for (int i = 0; i < sourceIndices.Count; i++)
            {
                int si = sourceIndices[i];
                if (si == targetIdx) continue;
                var src = pmx.Morph[si];
                absorbed.Add(src);

                for (int oi = 0; oi < src.Offsets.Count; oi++)
                {
                    var off = src.Offsets[oi];
                    if (off is IPXVertexMorphOffset vo && vo.Vertex != null)
                    {
                        var add = new V3(vo.Offset.X * scale, vo.Offset.Y * scale, vo.Offset.Z * scale);
                        if (vMap.TryGetValue(vo.Vertex, out IPXVertexMorphOffset existing))
                        {
                            existing.Offset = new V3(existing.Offset.X + add.X, existing.Offset.Y + add.Y, existing.Offset.Z + add.Z);
                        }
                        else
                        {
                            var created = ctx.Builder.VertexMorphOffset(vo.Vertex, add);
                            target.Offsets.Add(created);
                            vMap[vo.Vertex] = created;
                        }
                    }
                    else if (off is IPXUVMorphOffset uo && uo.Vertex != null)
                    {
                        var add = new V4(uo.Offset.X * scale, uo.Offset.Y * scale, uo.Offset.Z * scale, uo.Offset.W * scale);
                        if (uvMap.TryGetValue(uo.Vertex, out IPXUVMorphOffset existing))
                        {
                            existing.Offset = new V4(existing.Offset.X + add.X, existing.Offset.Y + add.Y, existing.Offset.Z + add.Z, existing.Offset.W + add.W);
                        }
                        else
                        {
                            var created = ctx.Builder.UVMorphOffset(uo.Vertex, add);
                            target.Offsets.Add(created);
                            uvMap[uo.Vertex] = created;
                        }
                    }
                    else if (off is IPXBoneMorphOffset bo && bo.Bone != null)
                    {
                        var addT = new V3(bo.Translation.X * scale, bo.Translation.Y * scale, bo.Translation.Z * scale);
                        var rotCopy = bo.Rotation != null ? new Q(bo.Rotation.X, bo.Rotation.Y, bo.Rotation.Z, bo.Rotation.W) : new Q(0f, 0f, 0f, 1f);
                        if (bMap.TryGetValue(bo.Bone, out IPXBoneMorphOffset existing))
                        {
                            existing.Translation = new V3(existing.Translation.X + addT.X, existing.Translation.Y + addT.Y, existing.Translation.Z + addT.Z);
                            existing.Rotation = MultiplyQ(existing.Rotation, rotCopy);
                        }
                        else
                        {
                            var created = ctx.Builder.BoneMorphOffset(bo.Bone, addT, rotCopy);
                            target.Offsets.Add(created);
                            bMap[bo.Bone] = created;
                        }
                    }
                    else if (off is IPXGroupMorphOffset go && go.Morph != null && !ReferenceEquals(go.Morph, target))
                    {
                        float r = go.Ratio * scale;
                        if (gMap.TryGetValue(go.Morph, out IPXGroupMorphOffset existing))
                            existing.Ratio += r;
                        else
                        {
                            var created = ctx.Builder.GroupMorphOffset(go.Morph, r);
                            target.Offsets.Add(created);
                            gMap[go.Morph] = created;
                        }
                    }
                    else if (off is IPXMaterialMorphOffset mo)
                    {
                        var copy = ctx.Builder.MaterialMorphOffset();
                        copy.Material = mo.Material;
                        copy.Op = mo.Op;
                        copy.Diffuse = new V4(mo.Diffuse.X, mo.Diffuse.Y, mo.Diffuse.Z, mo.Diffuse.W);
                        copy.Specular = new V3(mo.Specular.X, mo.Specular.Y, mo.Specular.Z);
                        copy.Power = mo.Power;
                        copy.Ambient = new V3(mo.Ambient.X, mo.Ambient.Y, mo.Ambient.Z);
                        copy.EdgeSize = mo.EdgeSize;
                        copy.EdgeColor = new V4(mo.EdgeColor.X, mo.EdgeColor.Y, mo.EdgeColor.Z, mo.EdgeColor.W);
                        copy.Tex = new V4(mo.Tex.X, mo.Tex.Y, mo.Tex.Z, mo.Tex.W);
                        copy.Sphere = new V4(mo.Sphere.X, mo.Sphere.Y, mo.Sphere.Z, mo.Sphere.W);
                        copy.Toon = new V4(mo.Toon.X, mo.Toon.Y, mo.Toon.Z, mo.Toon.W);
                        target.Offsets.Add(copy);
                    }
                    else if (off is IPXImpulseMorphOffset io)
                    {
                        var copy = ctx.Builder.ImpulseMorphOffset(
                            io.Body,
                            io.Local,
                            new V3(io.Velocity.X * scale, io.Velocity.Y * scale, io.Velocity.Z * scale),
                            new V3(io.Torque.X * scale, io.Torque.Y * scale, io.Torque.Z * scale));
                        target.Offsets.Add(copy);
                    }
                }
            }

            if (deleteSources && absorbed.Count > 0)
            {
                DeleteMorphsCascade(pmx, absorbed, out _, out _);
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            var afterMap = PmxIndexMap.Build(pmx);
            return new Dictionary<string, object>
            {
                ["targetIndex"] = afterMap.IndexOf(target),
                ["targetName"] = target.Name,
                ["mergedCount"] = absorbed.Count,
                ["deletedSources"] = deleteSources ? absorbed.Count : 0,
                ["totalOffsets"] = target.Offsets.Count,
                ["remainingMorphs"] = pmx.Morph.Count
            };
        }

        private object MorphCreateGroup(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);

            var members = args.GetArgsList("members");
            if (members == null || members.Count == 0)
                throw new BridgeException("INVALID_PARAMS", "Parameter 'members' must be a non-empty array of { morph, weight }.");

            var m = ctx.Builder.Morph();
            m.Name = args.RequireString("name");
            m.NameE = args.GetString("nameE", "") ?? "";
            m.Panel = args.Has("panel") ? ParseMorphPanel(args.GetRaw("panel")) : 4;
            m.Kind = args.GetBool("flip", false) ? MorphKind.Flip : MorphKind.Group;

            for (int i = 0; i < members.Count; i++)
            {
                var mem = members[i];
                var subMorph = map.ResolveMorphObj(mem.GetRaw("morph"));
                float ratio = mem.Has("weight") ? mem.GetFloat("weight", 1f) : mem.GetFloat("ratio", 1f);
                m.Offsets.Add(ctx.Builder.GroupMorphOffset(subMorph, ratio));
            }

            pmx.Morph.Add(m);
            int idx = pmx.Morph.Count - 1;

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Morph, ModelRefreshKind.All);

            var afterMap = PmxIndexMap.Build(pmx);
            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["morph"] = SerializeMorph(m, idx, afterMap, "compact"),
                ["memberCount"] = m.Offsets.Count,
                ["totalMorphs"] = pmx.Morph.Count
            };
        }

        // =====================================================================
        // DOMAIN: display
        // =====================================================================

        private object HandleDisplay(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "list": return DisplayList(ctx, args);
                case "get": return DisplayGet(ctx, args);
                case "create": return DisplayCreate(ctx, args);
                case "update": return DisplayUpdate(ctx, args);
                case "delete": return DisplayDelete(ctx, args);
                case "add_items": return DisplayAddItems(ctx, args);
                case "remove_items": return DisplayRemoveItems(ctx, args);
                case "auto_register_unregistered": return DisplayAutoRegister(ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'display." + action + "'.");
            }
        }

        private object DisplayList(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            bool includeItems = args.GetBool("includeItems", false);
            int maxItems = args.GetInt("maxItemsPerFrame", 50);

            var paged = ResponseShaper.Paginate(
                pmx.Node,
                ctx.Fold,
                (node, idx) => SerializeNode(node, idx, false, map, includeItems, maxItems),
                "display");

            paged["rootNode"] = pmx.RootNode != null
                ? SerializeNode(pmx.RootNode, -1, true, map, includeItems, maxItems, "root")
                : null;
            paged["expressionNode"] = pmx.ExpressionNode != null
                ? SerializeNode(pmx.ExpressionNode, -2, true, map, includeItems, maxItems, "expression")
                : null;
            return paged;
        }

        private object DisplayGet(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int customIdx;
            bool isSystem;
            string sysId;
            var node = ResolveDisplayNode(pmx, map, args, out customIdx, out isSystem, out sysId);
            var row = SerializeNode(node, customIdx, isSystem, map, includeItems: true, maxItems: int.MaxValue, sysId: sysId);
            if (ctx.Fold.Fields != null && ctx.Fold.Fields.Length > 0)
                row = ResponseShaper.Project(row, ctx.Fold.Fields);
            return row;
        }

        private object DisplayCreate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var node = ctx.Builder.Node();
            node.Name = args.RequireString("name");
            node.NameE = args.GetString("nameE", "") ?? "";

            var initItems = args.GetArgsList("items");
            if (initItems != null)
            {
                AddItemsToNode(ctx, map, node, initItems, deduplicate: true);
            }

            int idx;
            int? insertAt = args.GetNullableInt("insertAt");
            if (insertAt.HasValue && insertAt.Value >= 0 && insertAt.Value <= pmx.Node.Count)
            {
                pmx.Node.Insert(insertAt.Value, node);
                idx = insertAt.Value;
            }
            else
            {
                pmx.Node.Add(node);
                idx = pmx.Node.Count - 1;
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Node, ModelRefreshKind.None);

            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["frame"] = SerializeNode(node, idx, false, map, includeItems: true, maxItems: 50),
                ["totalFrames"] = pmx.Node.Count
            };
        }

        private object DisplayUpdate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int customIdx;
            bool isSystem;
            string sysId;
            var node = ResolveDisplayNode(pmx, map, args, out customIdx, out isSystem, out sysId);

            if (args.Has("name")) node.Name = args.GetString("name", node.Name);
            if (args.ContainsKey("nameE")) node.NameE = args.GetString("nameE", "") ?? "";

            ctx.CommitPmx(pmx, PmxUpdateObject.Node, null, UpdateObject.Node, ModelRefreshKind.None);

            return new Dictionary<string, object>
            {
                ["index"] = customIdx,
                ["frame"] = SerializeNode(node, customIdx, isSystem, map, includeItems: false, maxItems: 0, sysId: sysId)
            };
        }

        private object DisplayDelete(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int customIdx;
            bool isSystem;
            string sysId;
            ResolveDisplayNode(pmx, map, args, out customIdx, out isSystem, out sysId);

            if (isSystem || customIdx < 0)
                throw new BridgeException("INVALID_PARAMS", "System display frames (Root / Expression) cannot be deleted.");

            pmx.Node.RemoveAt(customIdx);
            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Node, ModelRefreshKind.None);

            return new Dictionary<string, object>
            {
                ["deletedIndex"] = customIdx,
                ["remainingFrames"] = pmx.Node.Count
            };
        }

        private object DisplayAddItems(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int customIdx;
            bool isSystem;
            string sysId;
            var node = ResolveDisplayNode(pmx, map, args, out customIdx, out isSystem, out sysId);

            var items = args.GetArgsList("items");
            if (items == null || items.Count == 0)
                throw new BridgeException("INVALID_PARAMS", "Parameter 'items' must be a non-empty array.");

            bool dedup = args.GetBool("deduplicate", true);
            int added = AddItemsToNode(ctx, map, node, items, dedup);

            if (added > 0)
                ctx.CommitPmx(pmx, PmxUpdateObject.Node, null, UpdateObject.Node, ModelRefreshKind.None);

            return new Dictionary<string, object>
            {
                ["added"] = added,
                ["itemCount"] = node.Items.Count
            };
        }

        private object DisplayRemoveItems(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int customIdx;
            bool isSystem;
            string sysId;
            var node = ResolveDisplayNode(pmx, map, args, out customIdx, out isSystem, out sysId);

            int removed = 0;
            if (args.GetBool("clearAll", false))
            {
                removed = node.Items.Count;
                node.Items.Clear();
            }
            else if (args.Has("indices"))
            {
                var idxArr = args.GetIntArray("indices");
                var unique = new List<int>(new HashSet<int>(idxArr));
                unique.Sort();
                for (int i = unique.Count - 1; i >= 0; i--)
                {
                    MeshHandlers.ValidateRange(unique[i], node.Items.Count, "display item");
                    node.Items.RemoveAt(unique[i]);
                    removed++;
                }
            }
            else if (args.Has("items"))
            {
                var items = args.GetArgsList("items");
                var rmBones = new HashSet<IPXBone>(ReferenceEqualityComparer<IPXBone>.Instance);
                var rmMorphs = new HashSet<IPXMorph>(ReferenceEqualityComparer<IPXMorph>.Instance);
                for (int i = 0; i < items.Count; i++)
                {
                    string type = (items[i].GetString("type", "bone") ?? "bone").Trim().ToLowerInvariant();
                    object target = items[i].Has("target") ? items[i].GetRaw("target") : (type == "morph" ? items[i].GetRaw("morph") : items[i].GetRaw("bone"));
                    if (type == "morph")
                        rmMorphs.Add(map.ResolveMorphObj(target));
                    else
                        rmBones.Add(map.ResolveBoneObj(target));
                }

                for (int i = node.Items.Count - 1; i >= 0; i--)
                {
                    var it = node.Items[i];
                    if ((it.IsBone && it.BoneItem?.Bone != null && rmBones.Contains(it.BoneItem.Bone)) ||
                        (it.IsMorph && it.MorphItem?.Morph != null && rmMorphs.Contains(it.MorphItem.Morph)))
                    {
                        node.Items.RemoveAt(i);
                        removed++;
                    }
                }
            }
            else
            {
                throw new BridgeException("INVALID_PARAMS", "Provide 'indices', 'items', or 'clearAll: true'.");
            }

            if (removed > 0)
                ctx.CommitPmx(pmx, PmxUpdateObject.Node, null, UpdateObject.Node, ModelRefreshKind.None);

            return new Dictionary<string, object>
            {
                ["removed"] = removed,
                ["remainingItems"] = node.Items.Count
            };
        }

        private object DisplayAutoRegister(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            bool includeMorphs = args.GetBool("includeMorphs", true);

            var regBones = new HashSet<IPXBone>(ReferenceEqualityComparer<IPXBone>.Instance);
            var regMorphs = new HashSet<IPXMorph>(ReferenceEqualityComparer<IPXMorph>.Instance);
            CollectRegisteredItems(pmx.RootNode, regBones, regMorphs);
            CollectRegisteredItems(pmx.ExpressionNode, regBones, regMorphs);
            for (int i = 0; i < pmx.Node.Count; i++)
                CollectRegisteredItems(pmx.Node[i], regBones, regMorphs);

            var missingBones = new List<IPXBone>();
            for (int i = 0; i < pmx.Bone.Count; i++)
            {
                var b = pmx.Bone[i];
                if (b != null && !regBones.Contains(b))
                    missingBones.Add(b);
            }

            string targetBoneFrameName = null;
            int registeredBones = 0;
            if (missingBones.Count > 0)
            {
                IPXNode boneFrame = null;
                if (args.Has("boneFrame"))
                {
                    int ci; bool isSys; string sid;
                    boneFrame = ResolveDisplayNodeKey(pmx, map, args.GetRaw("boneFrame"), out ci, out isSys, out sid);
                }
                else
                {
                    // Reuse existing "Unregistered" frame if present, else create one
                    for (int i = 0; i < pmx.Node.Count; i++)
                    {
                        if (string.Equals(pmx.Node[i].Name, "Unregistered", StringComparison.OrdinalIgnoreCase))
                        {
                            boneFrame = pmx.Node[i];
                            break;
                        }
                    }
                    if (boneFrame == null)
                    {
                        boneFrame = ctx.Builder.Node();
                        boneFrame.Name = "Unregistered";
                        boneFrame.NameE = "Unregistered";
                        pmx.Node.Add(boneFrame);
                    }
                }
                targetBoneFrameName = boneFrame.Name;
                for (int i = 0; i < missingBones.Count; i++)
                {
                    boneFrame.Items.Add(ctx.Builder.BoneNodeItem(missingBones[i]));
                    registeredBones++;
                }
            }

            int registeredMorphs = 0;
            if (includeMorphs && pmx.ExpressionNode != null)
            {
                for (int i = 0; i < pmx.Morph.Count; i++)
                {
                    var m = pmx.Morph[i];
                    if (m != null && !regMorphs.Contains(m))
                    {
                        pmx.ExpressionNode.Items.Add(ctx.Builder.MorphNodeItem(m));
                        registeredMorphs++;
                    }
                }
            }

            if (registeredBones > 0 || registeredMorphs > 0)
                ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Node, ModelRefreshKind.None);

            return new Dictionary<string, object>
            {
                ["registeredBones"] = registeredBones,
                ["registeredMorphs"] = registeredMorphs,
                ["targetBoneFrame"] = targetBoneFrameName
            };
        }

        // =====================================================================
        // Helpers: Bones
        // =====================================================================

        private static Dictionary<string, object> SerializeBone(IPXBone b, int idx, PmxIndexMap map, string detail)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = idx,
                ["name"] = b.Name ?? "",
                ["nameE"] = b.NameE ?? "",
                ["position"] = JsonCodec.V3ToArray(b.Position),
                ["parent"] = map.IndexOf(b.Parent),
                ["level"] = b.Level,
                ["flags"] = BuildBoneFlagsString(b),
                ["isIK"] = b.IsIK,
                ["isAfterPhysics"] = b.IsAfterPhysics
            };

            if (detail == "compact") return d;

            d["parentName"] = b.Parent != null ? b.Parent.Name : null;
            d["toBone"] = map.IndexOf(b.ToBone);
            d["toBoneName"] = b.ToBone != null ? b.ToBone.Name : null;
            d["toOffset"] = JsonCodec.V3ToArray(b.ToOffset);
            d["canRotate"] = b.IsRotation;
            d["canMove"] = b.IsTranslation;
            d["visible"] = b.Visible;
            d["controllable"] = b.Controllable;
            d["afterPhysics"] = b.IsAfterPhysics;
            d["appendRotate"] = b.IsAppendRotation;
            d["appendMove"] = b.IsAppendTranslation;
            d["appendLocal"] = b.IsAppendLocal;
            d["appendParent"] = map.IndexOf(b.AppendParent);
            d["appendParentName"] = b.AppendParent != null ? b.AppendParent.Name : null;
            d["appendRatio"] = JsonCodec.SanitizeFloat(b.AppendRatio);

            if (detail == "full")
            {
                d["isFixAxis"] = b.IsFixAxis;
                d["fixAxis"] = JsonCodec.V3ToArray(b.FixAxis);
                d["isLocalFrame"] = b.IsLocalFrame;
                if (b.IsLocalFrame)
                {
                    V3 lx, ly, lz;
                    b.GetLocalAxis(out lx, out ly, out lz);
                    d["localAxisX"] = JsonCodec.V3ToArray(lx);
                    d["localAxisY"] = JsonCodec.V3ToArray(ly);
                    d["localAxisZ"] = JsonCodec.V3ToArray(lz);
                }
                d["isExternal"] = b.IsExternal;
                d["externalKey"] = b.ExternalKey;
                if (b.IsIK && b.IK != null)
                {
                    var links = new List<object>(b.IK.Links.Count);
                    for (int li = 0; li < b.IK.Links.Count; li++)
                    {
                        var lk = b.IK.Links[li];
                        links.Add(new Dictionary<string, object>
                        {
                            ["linkIndex"] = li,
                            ["bone"] = map.IndexOf(lk.Bone),
                            ["boneName"] = lk.Bone != null ? lk.Bone.Name : null,
                            ["hasLimit"] = lk.IsLimit,
                            ["lowRad"] = JsonCodec.V3ToArray(lk.Low),
                            ["highRad"] = JsonCodec.V3ToArray(lk.High),
                            ["lowDeg"] = V3RadToDegArray(lk.Low),
                            ["highDeg"] = V3RadToDegArray(lk.High)
                        });
                    }
                    d["ik"] = new Dictionary<string, object>
                    {
                        ["target"] = map.IndexOf(b.IK.Target),
                        ["targetName"] = b.IK.Target != null ? b.IK.Target.Name : null,
                        ["loopCount"] = b.IK.LoopCount,
                        ["angleRad"] = JsonCodec.SanitizeFloat(b.IK.Angle),
                        ["angleLimitDeg"] = JsonCodec.SanitizeFloat(b.IK.Angle * Rad2Deg),
                        ["links"] = links
                    };
                }
                else
                {
                    d["ik"] = null;
                }
            }

            return d;
        }

        private static string BuildBoneFlagsString(IPXBone b)
        {
            var parts = new List<string>(8);
            if (b.IsRotation) parts.Add("R");
            if (b.IsTranslation) parts.Add("T");
            if (b.Visible) parts.Add("V");
            if (b.Controllable) parts.Add("C");
            if (b.IsIK) parts.Add("IK");
            if (b.IsAppendRotation || b.IsAppendTranslation) parts.Add("A");
            if (b.IsAfterPhysics) parts.Add("P");
            if (b.IsFixAxis) parts.Add("F");
            if (b.IsLocalFrame) parts.Add("L");
            return string.Join(",", parts.ToArray());
        }

        private static void ApplyBoneProps(IPXBone b, PmxIndexMap map, JsonArgs args, bool isCreate)
        {
            if (args.Has("name")) b.Name = args.GetString("name", b.Name);
            if (args.ContainsKey("nameE")) b.NameE = args.GetString("nameE", "") ?? "";
            if (args.Has("position")) b.Position = args.GetV3("position", b.Position);
            if (args.ContainsKey("parent"))
            {
                var newParent = MeshHandlers.ResolveNullableBone(map, args.GetRaw("parent"));
                if (!isCreate && newParent != null && WouldCreateBoneCycle(b, newParent))
                    throw new BridgeException("INVALID_PARAMS", "Setting parent to '" + newParent.Name + "' would create a bone hierarchy cycle.");
                b.Parent = newParent;
            }
            if (args.Has("level")) b.Level = args.GetInt("level", b.Level);

            if (args.ContainsKey("toBone"))
            {
                var tb = MeshHandlers.ResolveNullableBone(map, args.GetRaw("toBone"));
                b.ToBone = tb;
                if (tb == null && args.Has("toOffset"))
                    b.ToOffset = args.GetV3("toOffset", b.ToOffset);
            }
            else if (args.Has("toOffset"))
            {
                b.ToOffset = args.GetV3("toOffset", b.ToOffset);
            }

            if (args.Has("canRotate")) b.IsRotation = args.GetBool("canRotate", b.IsRotation);
            else if (args.Has("isRotation")) b.IsRotation = args.GetBool("isRotation", b.IsRotation);

            if (args.Has("canMove")) b.IsTranslation = args.GetBool("canMove", b.IsTranslation);
            else if (args.Has("isTranslation")) b.IsTranslation = args.GetBool("isTranslation", b.IsTranslation);

            if (args.Has("visible")) b.Visible = args.GetBool("visible", b.Visible);
            if (args.Has("controllable")) b.Controllable = args.GetBool("controllable", b.Controllable);

            if (args.Has("afterPhysics")) b.IsAfterPhysics = args.GetBool("afterPhysics", b.IsAfterPhysics);
            else if (args.Has("isAfterPhysics")) b.IsAfterPhysics = args.GetBool("isAfterPhysics", b.IsAfterPhysics);

            if (args.ContainsKey("appendParent"))
                b.AppendParent = MeshHandlers.ResolveNullableBone(map, args.GetRaw("appendParent"));
            if (args.Has("appendRatio"))
                b.AppendRatio = args.GetFloat("appendRatio", b.AppendRatio);
            if (args.Has("appendRotate")) b.IsAppendRotation = args.GetBool("appendRotate", b.IsAppendRotation);
            else if (args.Has("isAppendRotation")) b.IsAppendRotation = args.GetBool("isAppendRotation", b.IsAppendRotation);
            if (args.Has("appendMove")) b.IsAppendTranslation = args.GetBool("appendMove", b.IsAppendTranslation);
            else if (args.Has("isAppendTranslation")) b.IsAppendTranslation = args.GetBool("isAppendTranslation", b.IsAppendTranslation);
            if (args.Has("appendLocal")) b.IsAppendLocal = args.GetBool("appendLocal", b.IsAppendLocal);
            else if (args.Has("isAppendLocal")) b.IsAppendLocal = args.GetBool("isAppendLocal", b.IsAppendLocal);

            if (args.Has("isFixAxis")) b.IsFixAxis = args.GetBool("isFixAxis", b.IsFixAxis);
            if (args.Has("fixAxis"))
            {
                b.FixAxis = args.GetV3("fixAxis", b.FixAxis);
                if (!args.Has("isFixAxis")) b.IsFixAxis = true;
            }
            if (args.Has("isLocalFrame")) b.IsLocalFrame = args.GetBool("isLocalFrame", b.IsLocalFrame);
            if (args.Has("localAxisX") && args.Has("localAxisZ"))
            {
                b.SetLocalAxis(args.GetV3("localAxisX", new V3(1, 0, 0)), args.GetV3("localAxisZ", new V3(0, 0, 1)));
                if (!args.Has("isLocalFrame")) b.IsLocalFrame = true;
            }
            if (args.Has("isExternal")) b.IsExternal = args.GetBool("isExternal", b.IsExternal);
            if (args.Has("externalKey")) b.ExternalKey = args.GetInt("externalKey", b.ExternalKey);
        }

        private static IPXIKLink BuildIkLink(BridgeContext ctx, IPXBone linkBone, JsonArgs args)
        {
            var link = ctx.Builder.IKLink(linkBone);
            bool hasLimit = args.Has("hasLimit")
                ? args.GetBool("hasLimit", false)
                : args.GetBool("isLimit", args.Has("lowDeg") || args.Has("highDeg") || args.Has("low") || args.Has("high"));
            link.IsLimit = hasLimit;
            if (args.Has("lowDeg"))
            {
                var d = args.GetV3("lowDeg", new V3(0, 0, 0));
                link.Low = new V3(d.X * Deg2Rad, d.Y * Deg2Rad, d.Z * Deg2Rad);
            }
            else if (args.Has("low"))
            {
                link.Low = args.GetV3("low", new V3(0, 0, 0));
            }
            if (args.Has("highDeg"))
            {
                var d = args.GetV3("highDeg", new V3(0, 0, 0));
                link.High = new V3(d.X * Deg2Rad, d.Y * Deg2Rad, d.Z * Deg2Rad);
            }
            else if (args.Has("high"))
            {
                link.High = args.GetV3("high", new V3(0, 0, 0));
            }
            return link;
        }

        private static bool WouldCreateBoneCycle(IPXBone child, IPXBone proposedParent)
        {
            var cur = proposedParent;
            var visited = new HashSet<IPXBone>(ReferenceEqualityComparer<IPXBone>.Instance);
            while (cur != null && visited.Add(cur))
            {
                if (ReferenceEquals(cur, child)) return true;
                cur = cur.Parent;
            }
            return false;
        }

        private static void DeleteBonesCascade(
            IPXPmx pmx,
            HashSet<IPXBone> toDelete,
            Dictionary<IPXBone, IPXBone> remap,
            out int remappedVertices,
            out int reparentedChildren,
            out int removedIkLinks,
            out int removedMorphOffsets,
            out int removedDisplayItems,
            out int updatedBodies)
        {
            remappedVertices = 0;
            reparentedChildren = 0;
            removedIkLinks = 0;
            removedMorphOffsets = 0;
            removedDisplayItems = 0;
            updatedBodies = 0;

            // 1. Remap vertex weights
            for (int vi = 0; vi < pmx.Vertex.Count; vi++)
            {
                var v = pmx.Vertex[vi];
                bool hit = (v.Bone1 != null && toDelete.Contains(v.Bone1)) ||
                           (v.Bone2 != null && toDelete.Contains(v.Bone2)) ||
                           (v.Bone3 != null && toDelete.Contains(v.Bone3)) ||
                           (v.Bone4 != null && toDelete.Contains(v.Bone4));
                if (!hit) continue;
                remappedVertices++;

                var bones = new IPXBone[] { v.Bone1, v.Bone2, v.Bone3, v.Bone4 };
                var weights = new float[] { v.Weight1, v.Weight2, v.Weight3, v.Weight4 };
                var mergedB = new List<IPXBone>(4);
                var mergedW = new List<float>(4);

                for (int s = 0; s < 4; s++)
                {
                    var b = bones[s];
                    if (b == null) continue;
                    if (toDelete.Contains(b))
                        b = remap.TryGetValue(b, out IPXBone target) ? target : null;
                    if (b == null) continue;
                    float w = weights[s];
                    int found = -1;
                    for (int j = 0; j < mergedB.Count; j++)
                    {
                        if (ReferenceEquals(mergedB[j], b)) { found = j; break; }
                    }
                    if (found >= 0) mergedW[found] += w;
                    else { mergedB.Add(b); mergedW.Add(w); }
                }

                float sum = 0f;
                for (int j = 0; j < mergedW.Count; j++) sum += Math.Max(0f, mergedW[j]);
                if (sum > 1e-6f)
                {
                    for (int j = 0; j < mergedW.Count; j++) mergedW[j] = Math.Max(0f, mergedW[j]) / sum;
                }

                v.Bone1 = mergedB.Count > 0 ? mergedB[0] : null; v.Weight1 = mergedW.Count > 0 ? mergedW[0] : 0f;
                v.Bone2 = mergedB.Count > 1 ? mergedB[1] : null; v.Weight2 = mergedW.Count > 1 ? mergedW[1] : 0f;
                v.Bone3 = mergedB.Count > 2 ? mergedB[2] : null; v.Weight3 = mergedW.Count > 2 ? mergedW[2] : 0f;
                v.Bone4 = mergedB.Count > 3 ? mergedB[3] : null; v.Weight4 = mergedW.Count > 3 ? mergedW[3] : 0f;
                if (v.SDEF && (v.Bone1 == null || v.Bone2 == null || ReferenceEquals(v.Bone1, v.Bone2)))
                    v.SDEF = false;
            }

            // 2. Clean surviving bone references (Parent, ToBone, AppendParent, IK.Target, IK.Links)
            for (int bi = 0; bi < pmx.Bone.Count; bi++)
            {
                var b = pmx.Bone[bi];
                if (toDelete.Contains(b)) continue;

                if (b.Parent != null && toDelete.Contains(b.Parent))
                {
                    var np = remap.TryGetValue(b.Parent, out IPXBone r) ? r : null;
                    b.Parent = (np != null && !ReferenceEquals(np, b) && !WouldCreateBoneCycle(b, np)) ? np : null;
                    reparentedChildren++;
                }
                if (b.ToBone != null && toDelete.Contains(b.ToBone))
                    b.ToBone = null;
                if (b.AppendParent != null && toDelete.Contains(b.AppendParent))
                {
                    var np = remap.TryGetValue(b.AppendParent, out IPXBone r) ? r : null;
                    b.AppendParent = (np != null && !ReferenceEquals(np, b)) ? np : null;
                    if (b.AppendParent == null)
                    {
                        b.IsAppendRotation = false;
                        b.IsAppendTranslation = false;
                    }
                }
                if (b.IK != null)
                {
                    if (b.IK.Target != null && toDelete.Contains(b.IK.Target))
                        b.IK.Target = null;
                    for (int li = b.IK.Links.Count - 1; li >= 0; li--)
                    {
                        var lk = b.IK.Links[li];
                        if (lk != null && lk.Bone != null && toDelete.Contains(lk.Bone))
                        {
                            b.IK.Links.RemoveAt(li);
                            removedIkLinks++;
                        }
                    }
                }
            }

            // 3. Clean bone morph offsets
            for (int mi = 0; mi < pmx.Morph.Count; mi++)
            {
                var m = pmx.Morph[mi];
                if (!m.IsBone) continue;
                for (int oi = m.Offsets.Count - 1; oi >= 0; oi--)
                {
                    var off = m.Offsets[oi] as IPXBoneMorphOffset;
                    if (off != null && off.Bone != null && toDelete.Contains(off.Bone))
                    {
                        m.Offsets.RemoveAt(oi);
                        removedMorphOffsets++;
                    }
                }
            }

            // 4. Clean display frames
            removedDisplayItems += RemoveBoneItemsFromNode(pmx.RootNode, toDelete);
            removedDisplayItems += RemoveBoneItemsFromNode(pmx.ExpressionNode, toDelete);
            for (int ni = 0; ni < pmx.Node.Count; ni++)
                removedDisplayItems += RemoveBoneItemsFromNode(pmx.Node[ni], toDelete);

            // 5. Update rigid body bone refs
            for (int ri = 0; ri < pmx.Body.Count; ri++)
            {
                var rb = pmx.Body[ri];
                if (rb.Bone != null && toDelete.Contains(rb.Bone))
                {
                    rb.Bone = remap.TryGetValue(rb.Bone, out IPXBone r) ? r : null;
                    updatedBodies++;
                }
            }

            // 6. Remove deleted bones from pmx.Bone
            for (int bi = pmx.Bone.Count - 1; bi >= 0; bi--)
            {
                if (toDelete.Contains(pmx.Bone[bi]))
                    pmx.Bone.RemoveAt(bi);
            }
        }

        private static int RemoveBoneItemsFromNode(IPXNode node, HashSet<IPXBone> toDelete)
        {
            if (node == null || node.Items == null) return 0;
            int removed = 0;
            for (int i = node.Items.Count - 1; i >= 0; i--)
            {
                var it = node.Items[i];
                if (it != null && it.IsBone && it.BoneItem?.Bone != null && toDelete.Contains(it.BoneItem.Bone))
                {
                    node.Items.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        private static void AddBoneDepIfValid(
            int childIdx,
            int parentIdx,
            IPXPmx pmx,
            List<int>[] deps,
            List<int>[] dependents,
            int[] inDegree)
        {
            if (parentIdx < 0 || parentIdx == childIdx) return;
            var child = pmx.Bone[childIdx];
            var parent = pmx.Bone[parentIdx];
            // Only enforce dependency edge when parent's (IsAfterPhysics, Level) <= child's
            if (parent.IsAfterPhysics && !child.IsAfterPhysics) return;
            if (parent.IsAfterPhysics == child.IsAfterPhysics && parent.Level > child.Level) return;
            if (!deps[childIdx].Contains(parentIdx))
            {
                deps[childIdx].Add(parentIdx);
                dependents[parentIdx].Add(childIdx);
                inDegree[childIdx]++;
            }
        }

        private static Dictionary<string, object> BuildBoneTreeNode(
            IPXPmx pmx,
            List<int>[] children,
            int idx,
            int depth,
            int maxDepth,
            bool includeFlags,
            HashSet<int> visibleSet,
            HashSet<int> visited)
        {
            var b = pmx.Bone[idx];
            var node = new Dictionary<string, object>
            {
                ["index"] = idx,
                ["name"] = b.Name ?? "",
                ["nameE"] = b.NameE ?? "",
                ["level"] = b.Level
            };
            if (includeFlags) node["flags"] = BuildBoneFlagsString(b);

            var childNodes = new List<object>();
            if (depth < maxDepth && visited.Add(idx))
            {
                var list = children[idx];
                for (int i = 0; i < list.Count; i++)
                {
                    int ci = list[i];
                    if (visibleSet != null && !visibleSet.Contains(ci)) continue;
                    childNodes.Add(BuildBoneTreeNode(pmx, children, ci, depth + 1, maxDepth, includeFlags, visibleSet, visited));
                }
            }
            node["children"] = childNodes;
            return node;
        }

        private static void AppendBoneOutline(
            IPXPmx pmx,
            List<int>[] children,
            int idx,
            int depth,
            int maxDepth,
            bool includeFlags,
            HashSet<int> visibleSet,
            HashSet<int> visited,
            StringBuilder sb,
            ref int lines)
        {
            if (!visited.Add(idx)) return;
            var b = pmx.Bone[idx];
            for (int i = 0; i < depth; i++) sb.Append("  ");
            sb.Append('[').Append(idx).Append("] ").Append(b.Name ?? "");
            if (includeFlags)
            {
                string f = BuildBoneFlagsString(b);
                if (f.Length > 0) sb.Append(" (").Append(f).Append(')');
            }
            sb.Append('\n');
            lines++;

            if (depth >= maxDepth) return;
            var list = children[idx];
            for (int i = 0; i < list.Count; i++)
            {
                int ci = list[i];
                if (visibleSet != null && !visibleSet.Contains(ci)) continue;
                AppendBoneOutline(pmx, children, ci, depth + 1, maxDepth, includeFlags, visibleSet, visited, sb, ref lines);
            }
        }

        private static int ResolveBoneArg(PmxIndexMap map, JsonArgs args)
        {
            object key = args.Has("bone") ? args.GetRaw("bone")
                : (args.Has("index") ? args.GetRaw("index") : args.GetRaw("name"));
            return map.ResolveBone(key);
        }

        private static int[] ResolveBoneIndicesArg(PmxIndexMap map, JsonArgs args)
        {
            var rawList = args.GetList("bones") ?? args.GetList("indices");
            if (rawList != null && rawList.Count > 0)
            {
                var set = new HashSet<int>();
                var list = new List<int>(rawList.Count);
                for (int i = 0; i < rawList.Count; i++)
                {
                    int idx = map.ResolveBone(rawList[i]);
                    if (set.Add(idx)) list.Add(idx);
                }
                return list.ToArray();
            }
            if (args.Has("bone") || args.Has("index") || args.Has("name"))
                return new[] { ResolveBoneArg(map, args) };
            return new int[0];
        }

        // =====================================================================
        // Helpers: Morphs
        // =====================================================================

        private static Dictionary<string, object> SerializeMorph(IPXMorph m, int idx, PmxIndexMap map, string detail)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = idx,
                ["name"] = m.Name ?? "",
                ["nameE"] = m.NameE ?? "",
                ["panel"] = m.Panel,
                ["panelName"] = MorphPanelName(m.Panel),
                ["kind"] = m.Kind.ToString(),
                ["offsetCount"] = m.Offsets?.Count ?? 0
            };

            if (detail == "compact") return d;

            int cap = detail == "full" ? 100 : 10;
            int total = m.Offsets?.Count ?? 0;
            int take = Math.Min(cap, total);
            var preview = new List<object>(take);
            for (int i = 0; i < take; i++)
                preview.Add(SerializeMorphOffset(m.Offsets[i], i, m.Kind, map));
            d["offsetsPreview"] = preview;
            if (total > take)
                d["offsetsTruncated"] = true;
            return d;
        }

        private static Dictionary<string, object> SerializeMorphOffset(IPXMorphOffset off, int oi, MorphKind kind, PmxIndexMap map)
        {
            var d = new Dictionary<string, object> { ["offsetIndex"] = oi };
            if (off is IPXVertexMorphOffset vo)
            {
                d["vertex"] = map.IndexOf(vo.Vertex);
                d["offset"] = JsonCodec.V3ToArray(vo.Offset);
            }
            else if (off is IPXUVMorphOffset uo)
            {
                d["vertex"] = map.IndexOf(uo.Vertex);
                d["offset"] = JsonCodec.V4ToArray(uo.Offset);
            }
            else if (off is IPXBoneMorphOffset bo)
            {
                d["bone"] = map.IndexOf(bo.Bone);
                d["boneName"] = bo.Bone != null ? bo.Bone.Name : null;
                d["translation"] = JsonCodec.V3ToArray(bo.Translation);
                d["rotation"] = JsonCodec.QToArray(bo.Rotation);
                if (bo.Rotation != null)
                    d["rotationDeg"] = JsonCodec.V3ToArray(bo.Rotation.ToDeg());
            }
            else if (off is IPXMaterialMorphOffset mo)
            {
                d["material"] = map.IndexOf(mo.Material);
                d["materialName"] = mo.Material != null ? mo.Material.Name : "(all)";
                d["op"] = mo.Op;
                d["opName"] = mo.Op == 0 ? "mul" : "add";
                d["diffuse"] = JsonCodec.V4ToArray(mo.Diffuse);
                d["specular"] = JsonCodec.V3ToArray(mo.Specular);
                d["power"] = JsonCodec.SanitizeFloat(mo.Power);
                d["ambient"] = JsonCodec.V3ToArray(mo.Ambient);
                d["edgeColor"] = JsonCodec.V4ToArray(mo.EdgeColor);
                d["edgeSize"] = JsonCodec.SanitizeFloat(mo.EdgeSize);
                d["tex"] = JsonCodec.V4ToArray(mo.Tex);
                d["sphere"] = JsonCodec.V4ToArray(mo.Sphere);
                d["toon"] = JsonCodec.V4ToArray(mo.Toon);
            }
            else if (off is IPXGroupMorphOffset go)
            {
                d["morph"] = map.IndexOf(go.Morph);
                d["morphName"] = go.Morph != null ? go.Morph.Name : null;
                d["ratio"] = JsonCodec.SanitizeFloat(go.Ratio);
                d["weight"] = JsonCodec.SanitizeFloat(go.Ratio);
            }
            else if (off is IPXImpulseMorphOffset io)
            {
                d["body"] = map.IndexOf(io.Body);
                d["bodyName"] = io.Body != null ? io.Body.Name : null;
                d["local"] = io.Local;
                d["velocity"] = JsonCodec.V3ToArray(io.Velocity);
                d["torque"] = JsonCodec.V3ToArray(io.Torque);
            }
            return d;
        }

        private static IPXMorphOffset CreateMorphOffset(BridgeContext ctx, PmxIndexMap map, IPXMorph owner, JsonArgs a)
        {
            if (owner.IsVertex)
            {
                int vi = a.RequireInt("vertex");
                MeshHandlers.ValidateRange(vi, map.Pmx.Vertex.Count, "vertex");
                var off = a.GetV3("offset", new V3(0, 0, 0));
                return ctx.Builder.VertexMorphOffset(map.Pmx.Vertex[vi], off);
            }
            if (owner.IsUV)
            {
                int vi = a.RequireInt("vertex");
                MeshHandlers.ValidateRange(vi, map.Pmx.Vertex.Count, "vertex");
                var off = a.GetV4("offset", new V4(0, 0, 0, 0));
                return ctx.Builder.UVMorphOffset(map.Pmx.Vertex[vi], off);
            }
            if (owner.IsBone)
            {
                var bone = map.ResolveBoneObj(a.GetRaw("bone"));
                var trans = a.GetV3("translation", new V3(0, 0, 0));
                var rot = ParseQuaternionArg(a);
                return ctx.Builder.BoneMorphOffset(bone, trans, rot);
            }
            if (owner.IsMaterial)
            {
                var mo = ctx.Builder.MaterialMorphOffset();
                int op = ParseMaterialMorphOp(a.GetRaw("op"));
                mo.Op = op;
                mo.Clear(op == 0 ? 1f : 0f);
                ApplyMaterialMorphOffsetFields(mo, map, a);
                return mo;
            }
            if (owner.IsGroup || owner.IsFlip)
            {
                var targetMorph = map.ResolveMorphObj(a.GetRaw("morph"));
                if (ReferenceEquals(targetMorph, owner))
                    throw new BridgeException("INVALID_PARAMS", "Group/Flip morph cannot reference itself.");
                float ratio = a.Has("ratio") ? a.GetFloat("ratio", 1f) : a.GetFloat("weight", 1f);
                return ctx.Builder.GroupMorphOffset(targetMorph, ratio);
            }
            if (owner.IsImpulse)
            {
                var body = map.ResolveBodyObj(a.GetRaw("body"));
                bool local = a.GetBool("local", false);
                var vel = a.GetV3("velocity", new V3(0, 0, 0));
                var trq = a.GetV3("torque", new V3(0, 0, 0));
                return ctx.Builder.ImpulseMorphOffset(body, local, vel, trq);
            }
            throw new BridgeException("INVALID_PARAMS", "Unsupported morph kind '" + owner.Kind + "'.");
        }

        private static void ApplyMorphOffsetUpdate(IPXMorphOffset off, IPXMorph owner, PmxIndexMap map, JsonArgs a)
        {
            if (off is IPXVertexMorphOffset vo)
            {
                if (a.Has("vertex"))
                {
                    int vi = a.RequireInt("vertex");
                    MeshHandlers.ValidateRange(vi, map.Pmx.Vertex.Count, "vertex");
                    vo.Vertex = map.Pmx.Vertex[vi];
                }
                if (a.Has("offset")) vo.Offset = a.GetV3("offset", vo.Offset);
            }
            else if (off is IPXUVMorphOffset uo)
            {
                if (a.Has("vertex"))
                {
                    int vi = a.RequireInt("vertex");
                    MeshHandlers.ValidateRange(vi, map.Pmx.Vertex.Count, "vertex");
                    uo.Vertex = map.Pmx.Vertex[vi];
                }
                if (a.Has("offset")) uo.Offset = a.GetV4("offset", uo.Offset);
            }
            else if (off is IPXBoneMorphOffset bo)
            {
                if (a.Has("bone")) bo.Bone = map.ResolveBoneObj(a.GetRaw("bone"));
                if (a.Has("translation")) bo.Translation = a.GetV3("translation", bo.Translation);
                if (a.Has("rotation") || a.Has("rotationDeg") || a.Has("rotationRad"))
                    bo.Rotation = ParseQuaternionArg(a);
            }
            else if (off is IPXMaterialMorphOffset mo)
            {
                if (a.Has("op")) mo.Op = ParseMaterialMorphOp(a.GetRaw("op"));
                ApplyMaterialMorphOffsetFields(mo, map, a);
            }
            else if (off is IPXGroupMorphOffset go)
            {
                if (a.Has("morph"))
                {
                    var tm = map.ResolveMorphObj(a.GetRaw("morph"));
                    if (ReferenceEquals(tm, owner))
                        throw new BridgeException("INVALID_PARAMS", "Group/Flip morph cannot reference itself.");
                    go.Morph = tm;
                }
                if (a.Has("ratio")) go.Ratio = a.GetFloat("ratio", go.Ratio);
                else if (a.Has("weight")) go.Ratio = a.GetFloat("weight", go.Ratio);
            }
            else if (off is IPXImpulseMorphOffset io)
            {
                if (a.Has("body")) io.Body = map.ResolveBodyObj(a.GetRaw("body"));
                if (a.Has("local")) io.Local = a.GetBool("local", io.Local);
                if (a.Has("velocity")) io.Velocity = a.GetV3("velocity", io.Velocity);
                if (a.Has("torque")) io.Torque = a.GetV3("torque", io.Torque);
            }
        }

        private static void ApplyMaterialMorphOffsetFields(IPXMaterialMorphOffset mo, PmxIndexMap map, JsonArgs a)
        {
            if (a.ContainsKey("material"))
            {
                object mk = a.GetRaw("material");
                if (mk == null || (JsonCodec.TryToInt(mk, out int mi) && mi < 0))
                    mo.Material = null; // null = apply to all materials
                else
                    mo.Material = map.ResolveMaterialObj(mk);
            }
            if (a.Has("diffuse")) mo.Diffuse = a.GetV4("diffuse", mo.Diffuse);
            if (a.Has("specular")) mo.Specular = a.GetV3("specular", mo.Specular);
            if (a.Has("power")) mo.Power = a.GetFloat("power", mo.Power);
            if (a.Has("ambient")) mo.Ambient = a.GetV3("ambient", mo.Ambient);
            if (a.Has("edgeColor")) mo.EdgeColor = a.GetV4("edgeColor", mo.EdgeColor);
            if (a.Has("edgeSize")) mo.EdgeSize = a.GetFloat("edgeSize", mo.EdgeSize);
            if (a.Has("tex")) mo.Tex = a.GetV4("tex", mo.Tex);
            if (a.Has("sphere")) mo.Sphere = a.GetV4("sphere", mo.Sphere);
            if (a.Has("toon")) mo.Toon = a.GetV4("toon", mo.Toon);
        }

        private static void DeleteMorphsCascade(
            IPXPmx pmx,
            HashSet<IPXMorph> toDelete,
            out int removedGroupRefs,
            out int removedDisplayItems)
        {
            removedGroupRefs = 0;
            removedDisplayItems = 0;

            for (int mi = 0; mi < pmx.Morph.Count; mi++)
            {
                var m = pmx.Morph[mi];
                if (toDelete.Contains(m)) continue;
                if (!m.IsGroup && !m.IsFlip) continue;
                for (int oi = m.Offsets.Count - 1; oi >= 0; oi--)
                {
                    var go = m.Offsets[oi] as IPXGroupMorphOffset;
                    if (go != null && go.Morph != null && toDelete.Contains(go.Morph))
                    {
                        m.Offsets.RemoveAt(oi);
                        removedGroupRefs++;
                    }
                }
            }

            removedDisplayItems += RemoveMorphItemsFromNode(pmx.RootNode, toDelete);
            removedDisplayItems += RemoveMorphItemsFromNode(pmx.ExpressionNode, toDelete);
            for (int ni = 0; ni < pmx.Node.Count; ni++)
                removedDisplayItems += RemoveMorphItemsFromNode(pmx.Node[ni], toDelete);

            for (int mi = pmx.Morph.Count - 1; mi >= 0; mi--)
            {
                if (toDelete.Contains(pmx.Morph[mi]))
                    pmx.Morph.RemoveAt(mi);
            }
        }

        private static int RemoveMorphItemsFromNode(IPXNode node, HashSet<IPXMorph> toDelete)
        {
            if (node == null || node.Items == null) return 0;
            int removed = 0;
            for (int i = node.Items.Count - 1; i >= 0; i--)
            {
                var it = node.Items[i];
                if (it != null && it.IsMorph && it.MorphItem?.Morph != null && toDelete.Contains(it.MorphItem.Morph))
                {
                    node.Items.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        private static int ResolveMorphArg(PmxIndexMap map, JsonArgs args)
        {
            object key = args.Has("morph") ? args.GetRaw("morph")
                : (args.Has("index") ? args.GetRaw("index") : args.GetRaw("name"));
            return map.ResolveMorph(key);
        }

        private static int[] ResolveMorphIndicesArg(PmxIndexMap map, JsonArgs args)
        {
            var rawList = args.GetList("morphs") ?? args.GetList("indices");
            if (rawList != null && rawList.Count > 0)
            {
                var set = new HashSet<int>();
                var list = new List<int>(rawList.Count);
                for (int i = 0; i < rawList.Count; i++)
                {
                    int idx = map.ResolveMorph(rawList[i]);
                    if (set.Add(idx)) list.Add(idx);
                }
                return list.ToArray();
            }
            if (args.Has("morph") || args.Has("index") || args.Has("name"))
                return new[] { ResolveMorphArg(map, args) };
            return new int[0];
        }

        private static int ParseMorphPanel(object raw)
        {
            if (raw == null) return 4;
            if (JsonCodec.TryToInt(raw, out int n))
            {
                if (n >= 0 && n <= 4) return n;
                throw new BridgeException("INVALID_PARAMS", "Morph panel must be 0..4.");
            }
            string s = raw.ToString().Trim().ToLowerInvariant();
            switch (s)
            {
                case "system": case "sys": case "0": return 0;
                case "eyebrow": case "brow": case "まゆ": case "眉": case "1": return 1;
                case "eye": case "目": case "2": return 2;
                case "lip": case "mouth": case "リップ": case "口": case "3": return 3;
                case "other": case "その他": case "4": return 4;
                default:
                    throw new BridgeException("INVALID_PARAMS", "Invalid morph panel '" + raw + "'. Expected 0..4 or system|eyebrow|eye|lip|other.");
            }
        }

        private static string MorphPanelName(int panel)
        {
            switch (panel)
            {
                case 0: return "system";
                case 1: return "eyebrow";
                case 2: return "eye";
                case 3: return "lip";
                case 4: return "other";
                default: return panel.ToString();
            }
        }

        private static MorphKind ParseMorphKind(object raw)
        {
            if (raw == null) return MorphKind.Vertex;
            if (JsonCodec.TryToInt(raw, out int n) && n >= 0 && n <= 10)
                return (MorphKind)n;
            string s = raw.ToString().Trim().ToLowerInvariant();
            switch (s)
            {
                case "group": return MorphKind.Group;
                case "vertex": return MorphKind.Vertex;
                case "bone": return MorphKind.Bone;
                case "uv": return MorphKind.UV;
                case "uva1": return MorphKind.UVA1;
                case "uva2": return MorphKind.UVA2;
                case "uva3": return MorphKind.UVA3;
                case "uva4": return MorphKind.UVA4;
                case "material": return MorphKind.Material;
                case "flip": return MorphKind.Flip;
                case "impulse": return MorphKind.Impulse;
                default:
                    throw new BridgeException("INVALID_PARAMS", "Invalid morph kind '" + raw + "'.");
            }
        }

        private static int ParseMaterialMorphOp(object raw)
        {
            if (raw == null) return 0;
            if (JsonCodec.TryToInt(raw, out int n)) return n == 1 ? 1 : 0;
            string s = raw.ToString().Trim().ToLowerInvariant();
            if (s == "add" || s == "+" || s == "1") return 1;
            return 0;
        }

        private static Q ParseQuaternionArg(JsonArgs a)
        {
            if (a.Has("rotation"))
            {
                var v4 = a.GetV4("rotation");
                if (v4 != null) return new Q(v4.X, v4.Y, v4.Z, v4.W);
            }
            if (a.Has("rotationDeg"))
            {
                var deg = a.GetV3("rotationDeg", new V3(0, 0, 0));
                var q = new Q();
                q.FromDeg(deg.X, deg.Y, deg.Z);
                return q;
            }
            if (a.Has("rotationRad"))
            {
                var rad = a.GetV3("rotationRad", new V3(0, 0, 0));
                var q = new Q();
                q.FromRad(rad.X, rad.Y, rad.Z);
                return q;
            }
            return new Q(0f, 0f, 0f, 1f);
        }

        private static Q MultiplyQ(Q a, Q b)
        {
            if (a == null) return b ?? new Q(0, 0, 0, 1);
            if (b == null) return a;
            float x = a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y;
            float y = a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X;
            float z = a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W;
            float w = a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z;
            return new Q(x, y, z, w);
        }

        private static float[] V3RadToDegArray(V3 v)
        {
            if (v == null) return new[] { 0f, 0f, 0f };
            return new[]
            {
                JsonCodec.SanitizeFloat(v.X * Rad2Deg),
                JsonCodec.SanitizeFloat(v.Y * Rad2Deg),
                JsonCodec.SanitizeFloat(v.Z * Rad2Deg)
            };
        }

        // =====================================================================
        // Helpers: Display Frames
        // =====================================================================

        private static IPXNode ResolveDisplayNode(IPXPmx pmx, PmxIndexMap map, JsonArgs args, out int customIdx, out bool isSystem, out string sysId)
        {
            object key = args.Has("frame") ? args.GetRaw("frame")
                : (args.Has("node") ? args.GetRaw("node")
                    : (args.Has("index") ? args.GetRaw("index") : args.GetRaw("name")));
            return ResolveDisplayNodeKey(pmx, map, key, out customIdx, out isSystem, out sysId);
        }

        private static IPXNode ResolveDisplayNodeKey(IPXPmx pmx, PmxIndexMap map, object key, out int customIdx, out bool isSystem, out string sysId)
        {
            customIdx = -1;
            isSystem = false;
            sysId = null;

            if (key == null)
                throw new BridgeException("INVALID_PARAMS", "Missing required parameter 'frame'.");

            if (key is string s)
            {
                string lower = s.Trim().ToLowerInvariant();
                if (lower == "root" || lower == "ルート" ||
                    (pmx.RootNode != null && string.Equals(s, pmx.RootNode.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    isSystem = true;
                    sysId = "root";
                    return pmx.RootNode;
                }
                if (lower == "expression" || lower == "exp" || lower == "表情" ||
                    (pmx.ExpressionNode != null && string.Equals(s, pmx.ExpressionNode.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    isSystem = true;
                    sysId = "expression";
                    return pmx.ExpressionNode;
                }
            }
            else if (JsonCodec.TryToInt(key, out int rawInt))
            {
                if (rawInt == -1 && pmx.RootNode != null) { isSystem = true; sysId = "root"; return pmx.RootNode; }
                if (rawInt == -2 && pmx.ExpressionNode != null) { isSystem = true; sysId = "expression"; return pmx.ExpressionNode; }
            }

            customIdx = map.ResolveDisplay(key);
            return pmx.Node[customIdx];
        }

        private static Dictionary<string, object> SerializeNode(
            IPXNode node,
            int idx,
            bool isSystem,
            PmxIndexMap map,
            bool includeItems,
            int maxItems,
            string sysId = null)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = idx,
                ["name"] = node.Name ?? "",
                ["nameE"] = node.NameE ?? "",
                ["isSystem"] = isSystem,
                ["itemCount"] = node.Items?.Count ?? 0
            };
            if (!string.IsNullOrEmpty(sysId))
                d["systemId"] = sysId;

            if (includeItems && node.Items != null)
            {
                int take = Math.Min(maxItems, node.Items.Count);
                var items = new List<object>(take);
                for (int i = 0; i < take; i++)
                {
                    var it = node.Items[i];
                    if (it.IsBone)
                    {
                        var b = it.BoneItem?.Bone;
                        items.Add(new Dictionary<string, object>
                        {
                            ["itemIndex"] = i,
                            ["type"] = "bone",
                            ["targetIndex"] = map.IndexOf(b),
                            ["name"] = b != null ? b.Name : null,
                            ["nameE"] = b != null ? b.NameE : null
                        });
                    }
                    else if (it.IsMorph)
                    {
                        var m = it.MorphItem?.Morph;
                        items.Add(new Dictionary<string, object>
                        {
                            ["itemIndex"] = i,
                            ["type"] = "morph",
                            ["targetIndex"] = map.IndexOf(m),
                            ["name"] = m != null ? m.Name : null,
                            ["nameE"] = m != null ? m.NameE : null
                        });
                    }
                }
                d["items"] = items;
                if (node.Items.Count > take)
                    d["itemsTruncated"] = true;
            }

            return d;
        }

        private static int AddItemsToNode(BridgeContext ctx, PmxIndexMap map, IPXNode node, List<JsonArgs> items, bool deduplicate)
        {
            var existingBones = new HashSet<IPXBone>(ReferenceEqualityComparer<IPXBone>.Instance);
            var existingMorphs = new HashSet<IPXMorph>(ReferenceEqualityComparer<IPXMorph>.Instance);
            if (deduplicate)
                CollectRegisteredItems(node, existingBones, existingMorphs);

            int added = 0;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                string type = (it.GetString("type", null) ?? (it.Has("morph") ? "morph" : "bone")).Trim().ToLowerInvariant();
                object target = it.Has("target") ? it.GetRaw("target") : (type == "morph" ? it.GetRaw("morph") : it.GetRaw("bone"));
                if (type == "morph")
                {
                    var m = map.ResolveMorphObj(target);
                    if (deduplicate && !existingMorphs.Add(m)) continue;
                    node.Items.Add(ctx.Builder.MorphNodeItem(m));
                    added++;
                }
                else
                {
                    var b = map.ResolveBoneObj(target);
                    if (deduplicate && !existingBones.Add(b)) continue;
                    node.Items.Add(ctx.Builder.BoneNodeItem(b));
                    added++;
                }
            }
            return added;
        }

        private static void CollectRegisteredItems(IPXNode node, HashSet<IPXBone> bones, HashSet<IPXMorph> morphs)
        {
            if (node == null || node.Items == null) return;
            for (int i = 0; i < node.Items.Count; i++)
            {
                var it = node.Items[i];
                if (it == null) continue;
                if (it.IsBone && it.BoneItem?.Bone != null) bones.Add(it.BoneItem.Bone);
                else if (it.IsMorph && it.MorphItem?.Morph != null) morphs.Add(it.MorphItem.Morph);
            }
        }
    }
}
