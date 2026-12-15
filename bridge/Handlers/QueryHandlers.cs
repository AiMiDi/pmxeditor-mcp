using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using PEPlugin.Pmd;
using PEPlugin.Pmx;
using PEPlugin.SDX;
using PmxAgentBridge.Core;
using PmxAgentBridge.Server;

namespace PmxAgentBridge.Handlers
{
    public sealed class QueryHandlers : IOperationHandler
    {
        private static readonly string[] PanelNames = { "system", "eyebrow", "eye", "lip", "other" };

        private static readonly HashSet<string> ImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".png", ".jpg", ".jpeg", ".bmp", ".tga", ".dds", ".spa", ".sph", ".gif", ".tif", ".tiff"
        };

        private static readonly HashSet<string> BuiltinToons = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "toon01.bmp", "toon02.bmp", "toon03.bmp", "toon04.bmp", "toon05.bmp",
            "toon06.bmp", "toon07.bmp", "toon08.bmp", "toon09.bmp", "toon10.bmp"
        };

        public string[] Domains => new[] { "query" };

        public object Handle(string domain, string action, BridgeContext ctx, JsonArgs args)
        {
            return ctx.RunOnUi(() =>
            {
                var pmx = ctx.GetWorkingPmx();
                switch (action)
                {
                    // L0
                    case "snapshot": return QuerySnapshot(ctx, pmx);
                    // L1
                    case "bone_tree": return QueryBoneTree(pmx, args);
                    case "materials": return QueryMaterials(pmx, ctx.Fold, args);
                    case "morphs": return QueryMorphs(pmx, args);
                    case "display_frames": return QueryDisplayFrames(pmx, args);
                    case "physics": return QueryPhysics(pmx, args);
                    // L2
                    case "search": return QuerySearch(ctx, pmx, args);
                    // L3
                    case "bounds": return QueryBounds(ctx, pmx, args);
                    case "weights": return QueryWeights(ctx, pmx, args);
                    case "morph_impact": return QueryMorphImpact(pmx, args);
                    case "physics_graph": return QueryPhysicsGraph(pmx, args);
                    case "assets": return QueryAssets(ctx, pmx, args);
                    case "diagnostics": return RunDiagnosticsCore(ctx, pmx, args);
                    default:
                        throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'query." + action + "'.");
                }
            }, 30000);
        }

        // =====================================================================
        // L0 — query.snapshot
        // =====================================================================

        private static Dictionary<string, object> QuerySnapshot(BridgeContext ctx, IPXPmx pmx)
        {
            var map = PmxIndexMap.Build(pmx);
            bool? isDirty = ctx.Reflection.GetIsDirty(ctx.MainForm);
            string filePath = ctx.Connector?.Pmx?.CurrentPath ?? pmx.FilePath ?? "";
            var info = pmx.ModelInfo;
            string comment = info?.Comment ?? "";
            string commentE = info?.CommentE ?? "";

            // Global AABB
            var aabb = new AabbAcc();
            for (int i = 0; i < pmx.Vertex.Count; i++)
                aabb.Include(pmx.Vertex[i].Position);

            // Selection summary
            var selV = SelectionTransformHandlers.GetSelectedIndices(ctx, "vertex");
            var selF = SelectionTransformHandlers.GetSelectedIndices(ctx, "face");
            var selM = SelectionTransformHandlers.GetSelectedIndices(ctx, "material");
            var selB = SelectionTransformHandlers.GetSelectedIndices(ctx, "bone");
            var selMo = SelectionTransformHandlers.GetSelectedIndices(ctx, "morph");
            var selRb = SelectionTransformHandlers.GetSelectedIndices(ctx, "body");
            var selJ = SelectionTransformHandlers.GetSelectedIndices(ctx, "joint");

            var selBoneNames = new List<string>();
            for (int i = 0; i < selB.Length && i < 10; i++)
            {
                if (selB[i] >= 0 && selB[i] < pmx.Bone.Count)
                    selBoneNames.Add(pmx.Bone[selB[i]].Name ?? "");
            }
            var selMatNames = new List<string>();
            for (int i = 0; i < selM.Length && i < 10; i++)
            {
                if (selM[i] >= 0 && selM[i] < pmx.Material.Count)
                    selMatNames.Add(pmx.Material[selM[i]].Name ?? "");
            }

            // Health summary
            var diagArgs = new JsonArgs(new Dictionary<string, object>
            {
                ["maxSamples"] = 0,
                ["runPluginCheckers"] = false
            });
            var diag = RunDiagnosticsCore(ctx, pmx, diagArgs);
            var diagSummary = diag["summary"] as Dictionary<string, object>;
            var diagChecks = diag["checks"] as List<Dictionary<string, object>>;
            var topIssues = new List<Dictionary<string, object>>();
            if (diagChecks != null)
            {
                for (int i = 0; i < diagChecks.Count && topIssues.Count < 8; i++)
                {
                    var c = diagChecks[i];
                    topIssues.Add(new Dictionary<string, object>
                    {
                        ["id"] = c["id"],
                        ["severity"] = c["severity"],
                        ["count"] = c["count"],
                        ["message"] = c["message"]
                    });
                }
            }

            return new Dictionary<string, object>
            {
                ["source"] = "live",
                ["filePath"] = filePath,
                ["version"] = pmx.Header.Version,
                ["encoding"] = pmx.Header.StringEncode == 1 ? "UTF8" : "UTF16",
                ["uvaCount"] = pmx.Header.UVACount,
                ["dirty"] = isDirty,
                ["undo"] = new Dictionary<string, object>
                {
                    ["undoCount"] = ctx.Connector?.Form?.UndoCount ?? 0,
                    ["redoCount"] = ctx.Connector?.Form?.RedoCount ?? 0
                },
                ["modelInfo"] = new Dictionary<string, object>
                {
                    ["name"] = info?.ModelName ?? "",
                    ["nameE"] = info?.ModelNameE ?? "",
                    ["commentPreview"] = Truncate(comment, 400),
                    ["commentLength"] = comment.Length,
                    ["commentEPreview"] = Truncate(commentE, 400),
                    ["commentELength"] = commentE.Length
                },
                ["counts"] = new Dictionary<string, object>
                {
                    ["vertices"] = pmx.Vertex.Count,
                    ["faces"] = map.TotalFaceCount,
                    ["materials"] = pmx.Material.Count,
                    ["bones"] = pmx.Bone.Count,
                    ["morphs"] = pmx.Morph.Count,
                    ["displayFrames"] = pmx.Node.Count,
                    ["bodies"] = pmx.Body.Count,
                    ["joints"] = pmx.Joint.Count,
                    ["softBodies"] = pmx.SoftBody.Count
                },
                ["bounds"] = aabb.ToDict(),
                ["selection"] = new Dictionary<string, object>
                {
                    ["vertices"] = selV.Length,
                    ["faces"] = selF.Length,
                    ["materials"] = selM.Length,
                    ["bones"] = selB.Length,
                    ["morphs"] = selMo.Length,
                    ["bodies"] = selRb.Length,
                    ["joints"] = selJ.Length,
                    ["selectedBoneNames"] = selBoneNames,
                    ["selectedMaterialNames"] = selMatNames
                },
                ["health"] = new Dictionary<string, object>
                {
                    ["errors"] = diagSummary != null ? diagSummary["errors"] : 0,
                    ["warnings"] = diagSummary != null ? diagSummary["warnings"] : 0,
                    ["infos"] = diagSummary != null ? diagSummary["infos"] : 0,
                    ["topIssues"] = topIssues
                }
            };
        }

        // =====================================================================
        // L1 — Structural Indexes & Trees
        // =====================================================================

        private static Dictionary<string, object> QueryBoneTree(IPXPmx pmx, JsonArgs args)
        {
            var map = PmxIndexMap.Build(pmx);
            object rootKey = args.GetRaw("rootBone");
            int? maxDepth = args.GetNullableInt("maxDepth");
            string filter = args.GetString("filter");
            bool includeFlags = args.GetBool("includeFlags", true);
            string format = (args.GetString("format", "outline") ?? "outline").Trim().ToLowerInvariant();

            int n = pmx.Bone.Count;
            var parentIdx = new int[n];
            var children = new List<int>[n];
            for (int i = 0; i < n; i++) children[i] = new List<int>();

            var roots = new List<int>();
            for (int i = 0; i < n; i++)
            {
                int pi = map.IndexOf(pmx.Bone[i].Parent);
                if (pi == i) pi = -1; // self-parent guard
                parentIdx[i] = pi;
                if (pi >= 0) children[pi].Add(i);
                else roots.Add(i);
            }

            if (rootKey != null)
            {
                int rIdx = map.ResolveBone(rootKey, true);
                roots = new List<int> { rIdx };
            }

            // Optional filter: keep matching nodes and all their ancestors
            bool[] keep = null;
            if (!string.IsNullOrWhiteSpace(filter))
            {
                Regex rx = null;
                try { rx = new Regex(filter, RegexOptions.IgnoreCase); } catch { }
                keep = new bool[n];
                for (int i = 0; i < n; i++)
                {
                    var b = pmx.Bone[i];
                    bool hit = (!string.IsNullOrEmpty(b.Name) && (b.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 || (rx != null && rx.IsMatch(b.Name)))) ||
                               (!string.IsNullOrEmpty(b.NameE) && (b.NameE.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 || (rx != null && rx.IsMatch(b.NameE))));
                    if (hit)
                    {
                        int cur = i;
                        int guard = 0;
                        while (cur >= 0 && !keep[cur] && guard++ <= n)
                        {
                            keep[cur] = true;
                            cur = parentIdx[cur];
                        }
                    }
                }
            }

            var visited = new bool[n];
            int shown = 0;

            if (format == "tree")
            {
                Func<int, int, Dictionary<string, object>> buildNode = null;
                buildNode = (idx, depth) =>
                {
                    if (visited[idx]) return null;
                    if (keep != null && !keep[idx]) return null;
                    if (maxDepth.HasValue && depth > maxDepth.Value) return null;

                    visited[idx] = true;
                    shown++;
                    var b = pmx.Bone[idx];
                    var childList = new List<object>();
                    if (!maxDepth.HasValue || depth < maxDepth.Value)
                    {
                        var ch = children[idx];
                        for (int c = 0; c < ch.Count; c++)
                        {
                            var cn = buildNode(ch[c], depth + 1);
                            if (cn != null) childList.Add(cn);
                        }
                    }

                    var node = new Dictionary<string, object>
                    {
                        ["index"] = idx,
                        ["name"] = b.Name ?? "",
                        ["nameE"] = b.NameE ?? "",
                        ["parentIndex"] = parentIdx[idx],
                        ["depth"] = depth,
                        ["position"] = JsonCodec.V3ToArray(b.Position),
                        ["children"] = childList
                    };
                    if (includeFlags)
                        node["flags"] = BuildBoneFlagString(b);
                    return node;
                };

                var treeRoots = new List<object>();
                for (int r = 0; r < roots.Count; r++)
                {
                    var rn = buildNode(roots[r], 0);
                    if (rn != null) treeRoots.Add(rn);
                }

                return new Dictionary<string, object>
                {
                    ["format"] = "tree",
                    ["totalBones"] = n,
                    ["shownBones"] = shown,
                    ["roots"] = treeRoots
                };
            }
            else
            {
                var sb = new StringBuilder();
                Action<int, int> emitLine = null;
                emitLine = (idx, depth) =>
                {
                    if (visited[idx]) return;
                    if (keep != null && !keep[idx]) return;
                    if (maxDepth.HasValue && depth > maxDepth.Value) return;

                    visited[idx] = true;
                    shown++;
                    var b = pmx.Bone[idx];
                    if (sb.Length > 0) sb.Append('\n');
                    for (int s = 0; s < depth; s++) sb.Append("  ");
                    sb.Append('[').Append(idx).Append("] ").Append(b.Name ?? "");
                    if (includeFlags)
                    {
                        string fl = BuildBoneFlagString(b);
                        if (fl.Length > 0) sb.Append(" (").Append(fl).Append(')');
                    }

                    if (!maxDepth.HasValue || depth < maxDepth.Value)
                    {
                        var ch = children[idx];
                        for (int c = 0; c < ch.Count; c++)
                            emitLine(ch[c], depth + 1);
                    }
                };

                for (int r = 0; r < roots.Count; r++)
                    emitLine(roots[r], 0);

                return new Dictionary<string, object>
                {
                    ["format"] = "outline",
                    ["totalBones"] = n,
                    ["shownBones"] = shown,
                    ["outline"] = sb.ToString()
                };
            }
        }

        private static Dictionary<string, object> QueryMaterials(IPXPmx pmx, FoldOptions fold, JsonArgs args)
        {
            var map = PmxIndexMap.Build(pmx);
            string filter = args.GetString("filter");
            int offset = Math.Max(0, args.GetInt("offset", fold.Offset));
            int limit = args.Has("limit") ? args.GetInt("limit", 200) : Math.Max(fold.Limit, 200);
            if (limit <= 0) limit = 200;
            if (limit > ResponseShaper.MaxLimit) limit = ResponseShaper.MaxLimit;

            var matched = new List<KeyValuePair<int, IPXMaterial>>();
            for (int i = 0; i < pmx.Material.Count; i++)
            {
                var m = pmx.Material[i];
                if (!string.IsNullOrWhiteSpace(filter))
                {
                    bool hit = (!string.IsNullOrEmpty(m.Name) && m.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) ||
                               (!string.IsNullOrEmpty(m.NameE) && m.NameE.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!hit) continue;
                }
                matched.Add(new KeyValuePair<int, IPXMaterial>(i, m));
            }

            var pageFold = new FoldOptions { Offset = offset, Limit = limit, Fields = fold.Fields, Detail = fold.Detail, MaxChars = fold.MaxChars };
            return ResponseShaper.PaginateIndexed(matched, pageFold, (m, idx) =>
            {
                var verts = new HashSet<int>();
                for (int fi = 0; fi < m.Faces.Count; fi++)
                {
                    var f = m.Faces[fi];
                    int i1 = map.IndexOf(f.Vertex1); if (i1 >= 0) verts.Add(i1);
                    int i2 = map.IndexOf(f.Vertex2); if (i2 >= 0) verts.Add(i2);
                    int i3 = map.IndexOf(f.Vertex3); if (i3 >= 0) verts.Add(i3);
                }
                return new Dictionary<string, object>
                {
                    ["index"] = idx,
                    ["name"] = m.Name ?? "",
                    ["nameE"] = m.NameE ?? "",
                    ["faceCount"] = m.Faces.Count,
                    ["vertexCount"] = verts.Count,
                    ["alpha"] = m.Diffuse != null ? JsonCodec.SanitizeFloat(m.Diffuse.W) : 1f,
                    ["bothDraw"] = m.BothDraw,
                    ["edge"] = m.Edge,
                    ["primitiveType"] = m.PrimitiveType.ToString(),
                    ["tex"] = m.Tex ?? "",
                    ["toon"] = m.Toon ?? "",
                    ["sphere"] = m.Sphere ?? "",
                    ["sphereMode"] = m.SphereMode.ToString()
                };
            }, "material");
        }

        private static Dictionary<string, object> QueryMorphs(IPXPmx pmx, JsonArgs args)
        {
            int? panelFilter = ParsePanelFilter(args.GetRaw("panel"));
            string kindFilter = args.GetString("kind");
            string filter = args.GetString("filter");
            string groupBy = (args.GetString("groupBy", "panel") ?? "panel").Trim().ToLowerInvariant();

            var rows = new List<Dictionary<string, object>>();
            for (int i = 0; i < pmx.Morph.Count; i++)
            {
                var mo = pmx.Morph[i];
                if (panelFilter.HasValue && mo.Panel != panelFilter.Value) continue;
                if (!string.IsNullOrWhiteSpace(kindFilter) && !string.Equals(mo.Kind.ToString(), kindFilter, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrWhiteSpace(filter))
                {
                    bool hit = (!string.IsNullOrEmpty(mo.Name) && mo.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) ||
                               (!string.IsNullOrEmpty(mo.NameE) && mo.NameE.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!hit) continue;
                }

                string pName = (mo.Panel >= 0 && mo.Panel < PanelNames.Length) ? PanelNames[mo.Panel] : mo.Panel.ToString();
                rows.Add(new Dictionary<string, object>
                {
                    ["index"] = i,
                    ["name"] = mo.Name ?? "",
                    ["nameE"] = mo.NameE ?? "",
                    ["panel"] = mo.Panel,
                    ["panelName"] = pName,
                    ["kind"] = mo.Kind.ToString(),
                    ["offsetCount"] = mo.Offsets.Count
                });
            }

            if (groupBy == "none")
            {
                return new Dictionary<string, object>
                {
                    ["total"] = rows.Count,
                    ["groupBy"] = "none",
                    ["items"] = rows
                };
            }

            var groups = new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rows.Count; i++)
            {
                string key = groupBy == "kind" ? rows[i]["kind"].ToString() : rows[i]["panelName"].ToString();
                if (!groups.TryGetValue(key, out var list))
                {
                    list = new List<Dictionary<string, object>>();
                    groups[key] = list;
                }
                list.Add(rows[i]);
            }

            return new Dictionary<string, object>
            {
                ["total"] = rows.Count,
                ["groupBy"] = groupBy,
                ["groups"] = groups
            };
        }

        private static Dictionary<string, object> QueryDisplayFrames(IPXPmx pmx, JsonArgs args)
        {
            var map = PmxIndexMap.Build(pmx);
            bool includeItems = args.GetBool("includeItems", true);
            int maxItems = Math.Max(0, args.GetInt("maxItemsPerFrame", 50));

            Func<IPXNode, int, Dictionary<string, object>> describeNode = (node, idx) =>
            {
                if (node == null) return null;
                var d = new Dictionary<string, object>
                {
                    ["index"] = idx,
                    ["name"] = node.Name ?? "",
                    ["nameE"] = node.NameE ?? "",
                    ["itemCount"] = node.Items.Count
                };
                if (includeItems)
                {
                    int take = Math.Min(maxItems, node.Items.Count);
                    var items = new List<Dictionary<string, object>>(take);
                    for (int i = 0; i < take; i++)
                    {
                        var it = node.Items[i];
                        if (it.IsBone)
                        {
                            var b = it.BoneItem?.Bone;
                            items.Add(new Dictionary<string, object>
                            {
                                ["type"] = "bone",
                                ["index"] = map.IndexOf(b),
                                ["name"] = b?.Name ?? ""
                            });
                        }
                        else if (it.IsMorph)
                        {
                            var mo = it.MorphItem?.Morph;
                            items.Add(new Dictionary<string, object>
                            {
                                ["type"] = "morph",
                                ["index"] = map.IndexOf(mo),
                                ["name"] = mo?.Name ?? ""
                            });
                        }
                    }
                    d["items"] = items;
                    if (node.Items.Count > take)
                        d["truncatedItems"] = node.Items.Count - take;
                }
                return d;
            };

            var customNodes = new List<Dictionary<string, object>>(pmx.Node.Count);
            for (int i = 0; i < pmx.Node.Count; i++)
                customNodes.Add(describeNode(pmx.Node[i], i));

            return new Dictionary<string, object>
            {
                ["rootNode"] = describeNode(pmx.RootNode, -1),
                ["expressionNode"] = describeNode(pmx.ExpressionNode, -2),
                ["customCount"] = customNodes.Count,
                ["nodes"] = customNodes
            };
        }

        private static Dictionary<string, object> QueryPhysics(IPXPmx pmx, JsonArgs args)
        {
            var map = PmxIndexMap.Build(pmx);
            bool includeJoints = args.GetBool("includeJoints", true);
            bool includeSoftBodies = args.GetBool("includeSoftBodies", true);

            var byMode = new Dictionary<string, int>
            {
                ["Static"] = 0,
                ["Dynamic"] = 0,
                ["DynamicWithBone"] = 0
            };
            var byGroup = new Dictionary<string, int>();
            var bodies = new List<Dictionary<string, object>>(pmx.Body.Count);

            for (int i = 0; i < pmx.Body.Count; i++)
            {
                var rb = pmx.Body[i];
                string modeKey = rb.Mode.ToString();
                byMode[modeKey] = byMode.ContainsKey(modeKey) ? byMode[modeKey] + 1 : 1;

                string grpKey = rb.Group.ToString();
                byGroup[grpKey] = byGroup.ContainsKey(grpKey) ? byGroup[grpKey] + 1 : 1;

                int bi = map.IndexOf(rb.Bone);
                bodies.Add(new Dictionary<string, object>
                {
                    ["index"] = i,
                    ["name"] = rb.Name ?? "",
                    ["boneIndex"] = bi,
                    ["boneName"] = rb.Bone?.Name ?? "",
                    ["mode"] = modeKey,
                    ["group"] = rb.Group,
                    ["boxKind"] = rb.BoxKind.ToString().ToLowerInvariant(),
                    ["mass"] = JsonCodec.SanitizeFloat(rb.Mass)
                });
            }

            var result = new Dictionary<string, object>
            {
                ["bodyCount"] = pmx.Body.Count,
                ["jointCount"] = pmx.Joint.Count,
                ["softBodyCount"] = pmx.SoftBody.Count,
                ["bodiesByMode"] = byMode,
                ["bodiesByGroup"] = byGroup,
                ["bodies"] = bodies
            };

            if (includeJoints)
            {
                var joints = new List<Dictionary<string, object>>(pmx.Joint.Count);
                for (int i = 0; i < pmx.Joint.Count; i++)
                {
                    var j = pmx.Joint[i];
                    joints.Add(new Dictionary<string, object>
                    {
                        ["index"] = i,
                        ["name"] = j.Name ?? "",
                        ["kind"] = j.Kind.ToString(),
                        ["bodyA"] = map.IndexOf(j.BodyA),
                        ["bodyAName"] = j.BodyA?.Name ?? "",
                        ["bodyB"] = map.IndexOf(j.BodyB),
                        ["bodyBName"] = j.BodyB?.Name ?? ""
                    });
                }
                result["joints"] = joints;
            }

            if (includeSoftBodies)
            {
                var sbs = new List<Dictionary<string, object>>(pmx.SoftBody.Count);
                for (int i = 0; i < pmx.SoftBody.Count; i++)
                {
                    var sb = pmx.SoftBody[i];
                    sbs.Add(new Dictionary<string, object>
                    {
                        ["index"] = i,
                        ["name"] = sb.Name ?? "",
                        ["shape"] = sb.Shape.ToString(),
                        ["materialIndex"] = map.IndexOf(sb.Material),
                        ["materialName"] = sb.Material?.Name ?? "",
                        ["group"] = sb.Group,
                        ["totalMass"] = JsonCodec.SanitizeFloat(sb.TotalMass),
                        ["anchorCount"] = sb.Anchors?.Count ?? 0,
                        ["pinCount"] = sb.Pins?.Count ?? 0
                    });
                }
                result["softBodies"] = sbs;
            }

            return result;
        }

        // =====================================================================
        // L2 — query.search (Scoped / Filtered / Paginated across 9 entity types)
        // =====================================================================

        private static Dictionary<string, object> QuerySearch(BridgeContext ctx, IPXPmx pmx, JsonArgs args)
        {
            string entity = args.RequireString("entity").Trim().ToLowerInvariant();
            var map = PmxIndexMap.Build(pmx);
            var fold = FoldOptions.FromArgs(null, args);
            if (ctx.Fold != null)
            {
                if (!args.Has("offset")) fold.Offset = ctx.Fold.Offset;
                if (!args.Has("limit")) fold.Limit = ctx.Fold.Limit;
                if (!args.Has("fields") && ctx.Fold.Fields != null) fold.Fields = ctx.Fold.Fields;
                if (!args.Has("detail")) fold.Detail = ctx.Fold.Detail;
                if (!args.Has("maxChars")) fold.MaxChars = ctx.Fold.MaxChars;
                fold.Normalize();
            }

            string nameSub = args.GetString("name");
            string regexPat = args.GetString("regex");
            Regex rx = null;
            if (!string.IsNullOrWhiteSpace(regexPat))
            {
                try { rx = new Regex(regexPat, RegexOptions.IgnoreCase); }
                catch (Exception ex) { throw new BridgeException("INVALID_PARAMS", "Invalid regex: " + ex.Message); }
            }

            int[] explicitIndices = args.GetIntArray("indices");
            HashSet<int> indexSet = explicitIndices != null ? new HashSet<int>(explicitIndices) : null;
            int[] indexRange = args.GetIntArray("indexRange");
            int? rangeStart = (indexRange != null && indexRange.Length >= 2) ? (int?)indexRange[0] : null;
            int? rangeEnd = (indexRange != null && indexRange.Length >= 2) ? (int?)indexRange[1] : null;

            bool selectedOnly = args.GetBool("selectedOnly", false);
            HashSet<int> selectedSet = null;
            if (selectedOnly && entity != "display" && entity != "softbody")
                selectedSet = new HashSet<int>(SelectionTransformHandlers.GetSelectedIndices(ctx, entity));

            // Spatial AABB filter
            bool hasAabb = false;
            float aMinX = 0, aMinY = 0, aMinZ = 0, aMaxX = 0, aMaxY = 0, aMaxZ = 0;
            var aabbArgs = args.GetArgs("aabb");
            if (aabbArgs != null)
            {
                var mn = aabbArgs.GetV3("min");
                var mx = aabbArgs.GetV3("max");
                if (mn != null && mx != null)
                {
                    hasAabb = true;
                    aMinX = Math.Min(mn.X, mx.X); aMaxX = Math.Max(mn.X, mx.X);
                    aMinY = Math.Min(mn.Y, mx.Y); aMaxY = Math.Max(mn.Y, mx.Y);
                    aMinZ = Math.Min(mn.Z, mx.Z); aMaxZ = Math.Max(mn.Z, mx.Z);
                }
            }

            Func<V3, bool> inAabb = p => !hasAabb || (p != null &&
                p.X >= aMinX && p.X <= aMaxX &&
                p.Y >= aMinY && p.Y <= aMaxY &&
                p.Z >= aMinZ && p.Z <= aMaxZ);

            Func<int, bool> passIndex = i =>
                (indexSet == null || indexSet.Contains(i)) &&
                (!rangeStart.HasValue || (i >= rangeStart.Value && i <= rangeEnd.Value)) &&
                (selectedSet == null || selectedSet.Contains(i));

            Func<string, string, bool> passName = (n1, n2) =>
            {
                if (!string.IsNullOrWhiteSpace(nameSub))
                {
                    bool hit = (!string.IsNullOrEmpty(n1) && n1.IndexOf(nameSub, StringComparison.OrdinalIgnoreCase) >= 0) ||
                               (!string.IsNullOrEmpty(n2) && n2.IndexOf(nameSub, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!hit) return false;
                }
                if (rx != null)
                {
                    bool hit = (!string.IsNullOrEmpty(n1) && rx.IsMatch(n1)) ||
                               (!string.IsNullOrEmpty(n2) && rx.IsMatch(n2));
                    if (!hit) return false;
                }
                return true;
            };

            // Pre-resolve relational filters
            IPXMaterial matFilter = args.Has("material") ? map.ResolveMaterialObj(args.GetRaw("material"), true) : null;
            int matFilterIdx = matFilter != null ? map.IndexOf(matFilter) : -1;
            IPXBone boneFilter = args.Has("bone") ? map.ResolveBoneObj(args.GetRaw("bone"), true) : null;
            float minWeight = args.GetFloat("minWeight", 0.001f);
            IPXMorph morphFilter = args.Has("morph") ? map.ResolveMorphObj(args.GetRaw("morph"), true) : null;

            HashSet<int> matVerts = null;
            if (matFilter != null && entity == "vertex")
            {
                matVerts = new HashSet<int>();
                for (int fi = 0; fi < matFilter.Faces.Count; fi++)
                {
                    var f = matFilter.Faces[fi];
                    int i1 = map.IndexOf(f.Vertex1); if (i1 >= 0) matVerts.Add(i1);
                    int i2 = map.IndexOf(f.Vertex2); if (i2 >= 0) matVerts.Add(i2);
                    int i3 = map.IndexOf(f.Vertex3); if (i3 >= 0) matVerts.Add(i3);
                }
            }

            HashSet<int> morphVerts = null, morphBones = null, morphMats = null, morphBodies = null;
            if (morphFilter != null)
            {
                morphVerts = new HashSet<int>();
                morphBones = new HashSet<int>();
                morphMats = new HashSet<int>();
                morphBodies = new HashSet<int>();
                CollectMorphTargetsRecursive(morphFilter, map, morphVerts, morphBones, morphMats, morphBodies, new HashSet<IPXMorph>());
            }

            switch (entity)
            {
                case "vertex":
                {
                    string weightTypeFilter = args.GetString("weightType");
                    var matched = new List<KeyValuePair<int, IPXVertex>>();
                    for (int i = 0; i < pmx.Vertex.Count; i++)
                    {
                        if (!passIndex(i)) continue;
                        if (matVerts != null && !matVerts.Contains(i)) continue;
                        if (morphVerts != null && !morphVerts.Contains(i)) continue;
                        var v = pmx.Vertex[i];
                        if (!inAabb(v.Position)) continue;
                        if (boneFilter != null && SelectionTransformHandlers.GetVertexBoneWeight(v, boneFilter) < minWeight) continue;
                        if (!string.IsNullOrWhiteSpace(weightTypeFilter) &&
                            !string.Equals(GetWeightType(v), weightTypeFilter, StringComparison.OrdinalIgnoreCase)) continue;
                        matched.Add(new KeyValuePair<int, IPXVertex>(i, v));
                    }
                    return ResponseShaper.PaginateIndexed(matched, fold, (v, i) => ProjectVertex(v, i, map, fold.Detail), "vertex");
                }

                case "face":
                {
                    var matched = new List<KeyValuePair<int, IPXFace>>();
                    var allFaces = map.AllFaces;
                    int start = matFilterIdx >= 0 ? map.MaterialFaceStart[matFilterIdx] : 0;
                    int end = matFilterIdx >= 0 ? start + map.MaterialFaceCount[matFilterIdx] : allFaces.Count;
                    for (int i = start; i < end; i++)
                    {
                        if (!passIndex(i)) continue;
                        var f = allFaces[i];
                        if (hasAabb)
                        {
                            bool ok = inAabb(f.Vertex1?.Position) || inAabb(f.Vertex2?.Position) || inAabb(f.Vertex3?.Position);
                            if (!ok) continue;
                        }
                        if (boneFilter != null)
                        {
                            bool ok = SelectionTransformHandlers.GetVertexBoneWeight(f.Vertex1, boneFilter) >= minWeight ||
                                      SelectionTransformHandlers.GetVertexBoneWeight(f.Vertex2, boneFilter) >= minWeight ||
                                      SelectionTransformHandlers.GetVertexBoneWeight(f.Vertex3, boneFilter) >= minWeight;
                            if (!ok) continue;
                        }
                        matched.Add(new KeyValuePair<int, IPXFace>(i, f));
                    }
                    return ResponseShaper.PaginateIndexed(matched, fold, (f, i) => ProjectFace(f, i, map, fold.Detail), "face");
                }

                case "material":
                {
                    bool? bothDraw = args.GetNullableBool("bothDraw");
                    bool? hasTexture = args.GetNullableBool("hasTexture");
                    var matched = new List<KeyValuePair<int, IPXMaterial>>();
                    for (int i = 0; i < pmx.Material.Count; i++)
                    {
                        if (!passIndex(i)) continue;
                        if (morphMats != null && !morphMats.Contains(i)) continue;
                        var m = pmx.Material[i];
                        if (!passName(m.Name, m.NameE)) continue;
                        if (bothDraw.HasValue && m.BothDraw != bothDraw.Value) continue;
                        if (hasTexture.HasValue && (!string.IsNullOrWhiteSpace(m.Tex)) != hasTexture.Value) continue;
                        matched.Add(new KeyValuePair<int, IPXMaterial>(i, m));
                    }
                    return ResponseShaper.PaginateIndexed(matched, fold, (m, i) => ProjectMaterial(m, i, fold.Detail), "material");
                }

                case "bone":
                {
                    bool? hasIK = args.GetNullableBool("hasIK");
                    bool? isAfterPhysics = args.GetNullableBool("isAfterPhysics");
                    var matched = new List<KeyValuePair<int, IPXBone>>();
                    for (int i = 0; i < pmx.Bone.Count; i++)
                    {
                        if (!passIndex(i)) continue;
                        if (morphBones != null && !morphBones.Contains(i)) continue;
                        var b = pmx.Bone[i];
                        if (!passName(b.Name, b.NameE)) continue;
                        if (!inAabb(b.Position)) continue;
                        if (boneFilter != null && !ReferenceEquals(b.Parent, boneFilter)) continue;
                        if (hasIK.HasValue && b.IsIK != hasIK.Value) continue;
                        if (isAfterPhysics.HasValue && b.IsAfterPhysics != isAfterPhysics.Value) continue;
                        matched.Add(new KeyValuePair<int, IPXBone>(i, b));
                    }
                    return ResponseShaper.PaginateIndexed(matched, fold, (b, i) => ProjectBone(b, i, map, fold.Detail), "bone");
                }

                case "morph":
                {
                    string morphKind = args.GetString("morphKind");
                    int? panel = ParsePanelFilter(args.GetRaw("panel"));
                    var matched = new List<KeyValuePair<int, IPXMorph>>();
                    for (int i = 0; i < pmx.Morph.Count; i++)
                    {
                        if (!passIndex(i)) continue;
                        var mo = pmx.Morph[i];
                        if (!passName(mo.Name, mo.NameE)) continue;
                        if (panel.HasValue && mo.Panel != panel.Value) continue;
                        if (!string.IsNullOrWhiteSpace(morphKind) && !string.Equals(mo.Kind.ToString(), morphKind, StringComparison.OrdinalIgnoreCase)) continue;
                        matched.Add(new KeyValuePair<int, IPXMorph>(i, mo));
                    }
                    return ResponseShaper.PaginateIndexed(matched, fold, (mo, i) => ProjectMorph(mo, i, fold.Detail), "morph");
                }

                case "display":
                {
                    var matched = new List<KeyValuePair<int, IPXNode>>();
                    for (int i = 0; i < pmx.Node.Count; i++)
                    {
                        if (!passIndex(i)) continue;
                        var nd = pmx.Node[i];
                        if (!passName(nd.Name, nd.NameE)) continue;
                        matched.Add(new KeyValuePair<int, IPXNode>(i, nd));
                    }
                    return ResponseShaper.PaginateIndexed(matched, fold, (nd, i) => ProjectDisplay(nd, i, map, fold.Detail), "display");
                }

                case "body":
                {
                    string bodyMode = args.GetString("bodyMode");
                    int? bodyGroup = args.GetNullableInt("bodyGroup");
                    string boxKind = args.GetString("boxKind");
                    var matched = new List<KeyValuePair<int, IPXBody>>();
                    for (int i = 0; i < pmx.Body.Count; i++)
                    {
                        if (!passIndex(i)) continue;
                        if (morphBodies != null && !morphBodies.Contains(i)) continue;
                        var rb = pmx.Body[i];
                        if (!passName(rb.Name, rb.NameE)) continue;
                        if (!inAabb(rb.Position)) continue;
                        if (boneFilter != null && !ReferenceEquals(rb.Bone, boneFilter)) continue;
                        if (!string.IsNullOrWhiteSpace(bodyMode) && !string.Equals(rb.Mode.ToString(), bodyMode, StringComparison.OrdinalIgnoreCase)) continue;
                        if (bodyGroup.HasValue && rb.Group != bodyGroup.Value) continue;
                        if (!string.IsNullOrWhiteSpace(boxKind) && !string.Equals(rb.BoxKind.ToString(), boxKind, StringComparison.OrdinalIgnoreCase)) continue;
                        matched.Add(new KeyValuePair<int, IPXBody>(i, rb));
                    }
                    return ResponseShaper.PaginateIndexed(matched, fold, (rb, i) => ProjectBody(rb, i, map, fold.Detail), "body");
                }

                case "joint":
                {
                    var matched = new List<KeyValuePair<int, IPXJoint>>();
                    for (int i = 0; i < pmx.Joint.Count; i++)
                    {
                        if (!passIndex(i)) continue;
                        var j = pmx.Joint[i];
                        if (!passName(j.Name, j.NameE)) continue;
                        if (!inAabb(j.Position)) continue;
                        matched.Add(new KeyValuePair<int, IPXJoint>(i, j));
                    }
                    return ResponseShaper.PaginateIndexed(matched, fold, (j, i) => ProjectJoint(j, i, map, fold.Detail), "joint");
                }

                case "softbody":
                {
                    var matched = new List<KeyValuePair<int, IPXSoftBody>>();
                    for (int i = 0; i < pmx.SoftBody.Count; i++)
                    {
                        if (!passIndex(i)) continue;
                        var sb = pmx.SoftBody[i];
                        if (!passName(sb.Name, sb.NameE)) continue;
                        if (matFilter != null && !ReferenceEquals(sb.Material, matFilter)) continue;
                        matched.Add(new KeyValuePair<int, IPXSoftBody>(i, sb));
                    }
                    return ResponseShaper.PaginateIndexed(matched, fold, (sb, i) => ProjectSoftBody(sb, i, map, fold.Detail), "softbody");
                }

                default:
                    throw new BridgeException("INVALID_PARAMS", "Unknown search entity '" + entity + "'.");
            }
        }

        // =====================================================================
        // L3 — Deep Analytical / Relational Queries
        // =====================================================================

        private static Dictionary<string, object> QueryBounds(BridgeContext ctx, IPXPmx pmx, JsonArgs args)
        {
            string groupBy = (args.GetString("groupBy", "global") ?? "global").Trim().ToLowerInvariant();
            object target = args.GetRaw("target");
            float minWeight = args.GetFloat("minWeight", 0.05f);
            var map = PmxIndexMap.Build(pmx);

            if (groupBy == "global")
            {
                var acc = new AabbAcc();
                for (int i = 0; i < pmx.Vertex.Count; i++) acc.Include(pmx.Vertex[i].Position);
                var d = acc.ToDict();
                d["groupBy"] = "global";
                d["vertexCount"] = pmx.Vertex.Count;
                d["faceCount"] = map.TotalFaceCount;
                return d;
            }

            if (groupBy == "selection")
            {
                var acc = new AabbAcc();
                var selV = SelectionTransformHandlers.GetSelectedIndices(ctx, "vertex");
                var selF = SelectionTransformHandlers.GetSelectedIndices(ctx, "face");
                for (int i = 0; i < selV.Length; i++)
                {
                    if (selV[i] >= 0 && selV[i] < pmx.Vertex.Count)
                        acc.Include(pmx.Vertex[selV[i]].Position);
                }
                var d = acc.ToDict();
                d["groupBy"] = "selection";
                d["vertexCount"] = selV.Length;
                d["faceCount"] = selF.Length;
                return d;
            }

            if (groupBy == "material")
            {
                var groups = new List<Dictionary<string, object>>();
                int start = 0, end = pmx.Material.Count;
                if (target != null)
                {
                    int mi = map.ResolveMaterial(target, true);
                    start = mi; end = mi + 1;
                }
                for (int mi = start; mi < end; mi++)
                {
                    var m = pmx.Material[mi];
                    var acc = new AabbAcc();
                    var vSet = new HashSet<int>();
                    for (int fi = 0; fi < m.Faces.Count; fi++)
                    {
                        var f = m.Faces[fi];
                        int i1 = map.IndexOf(f.Vertex1); if (i1 >= 0 && vSet.Add(i1)) acc.Include(f.Vertex1.Position);
                        int i2 = map.IndexOf(f.Vertex2); if (i2 >= 0 && vSet.Add(i2)) acc.Include(f.Vertex2.Position);
                        int i3 = map.IndexOf(f.Vertex3); if (i3 >= 0 && vSet.Add(i3)) acc.Include(f.Vertex3.Position);
                    }
                    var row = acc.ToDict();
                    row["index"] = mi;
                    row["name"] = m.Name ?? "";
                    row["vertexCount"] = vSet.Count;
                    row["faceCount"] = m.Faces.Count;
                    groups.Add(row);
                }
                return new Dictionary<string, object> { ["groupBy"] = "material", ["groups"] = groups };
            }

            if (groupBy == "bone")
            {
                if (target != null)
                {
                    int bi = map.ResolveBone(target, true);
                    var b = pmx.Bone[bi];
                    var acc = new AabbAcc();
                    int vCount = 0;
                    for (int i = 0; i < pmx.Vertex.Count; i++)
                    {
                        var v = pmx.Vertex[i];
                        if (SelectionTransformHandlers.GetVertexBoneWeight(v, b) >= minWeight)
                        {
                            acc.Include(v.Position);
                            vCount++;
                        }
                    }
                    var row = acc.ToDict();
                    row["index"] = bi;
                    row["name"] = b.Name ?? "";
                    row["vertexCount"] = vCount;
                    row["bonePosition"] = JsonCodec.V3ToArray(b.Position);
                    return new Dictionary<string, object>
                    {
                        ["groupBy"] = "bone",
                        ["minWeight"] = minWeight,
                        ["groups"] = new List<Dictionary<string, object>> { row }
                    };
                }

                // Compute bounds for all bones in a single O(V) pass!
                var accs = new AabbAcc[pmx.Bone.Count];
                var counts = new int[pmx.Bone.Count];
                for (int i = 0; i < pmx.Vertex.Count; i++)
                {
                    var v = pmx.Vertex[i];
                    IncludeBoneWeight(accs, counts, map, v.Bone1, v.Weight1, minWeight, v.Position);
                    IncludeBoneWeight(accs, counts, map, v.Bone2, v.Weight2, minWeight, v.Position);
                    IncludeBoneWeight(accs, counts, map, v.Bone3, v.Weight3, minWeight, v.Position);
                    IncludeBoneWeight(accs, counts, map, v.Bone4, v.Weight4, minWeight, v.Position);
                }

                var groups = new List<Dictionary<string, object>>();
                for (int bi = 0; bi < pmx.Bone.Count; bi++)
                {
                    if (counts[bi] == 0) continue;
                    var row = accs[bi].ToDict();
                    row["index"] = bi;
                    row["name"] = pmx.Bone[bi].Name ?? "";
                    row["vertexCount"] = counts[bi];
                    groups.Add(row);
                }
                return new Dictionary<string, object> { ["groupBy"] = "bone", ["minWeight"] = minWeight, ["groups"] = groups };
            }

            throw new BridgeException("INVALID_PARAMS", "Unknown groupBy '" + groupBy + "'.");
        }

        private static Dictionary<string, object> QueryWeights(BridgeContext ctx, IPXPmx pmx, JsonArgs args)
        {
            string mode = (args.GetString("mode", "unnormalized") ?? "unnormalized").Trim().ToLowerInvariant();
            object target = args.GetRaw("target");
            float minWeight = args.GetFloat("minWeight", 0.001f);
            float eps = args.GetFloat("eps", 0.001f);
            int sampleLimit = Math.Max(0, Math.Min(200, args.GetInt("sampleLimit", 20)));
            var map = PmxIndexMap.Build(pmx);

            if (mode == "by_bone")
            {
                if (target == null)
                    throw new BridgeException("INVALID_PARAMS", "mode='by_bone' requires 'target' (bone index or name).");

                int bi = map.ResolveBone(target, true);
                var bone = pmx.Bone[bi];

                // Build vertex -> material index map in O(F)
                var vertMats = new List<int>[pmx.Vertex.Count];
                for (int mi = 0; mi < pmx.Material.Count; mi++)
                {
                    var faces = pmx.Material[mi].Faces;
                    for (int fi = 0; fi < faces.Count; fi++)
                    {
                        var f = faces[fi];
                        TagVertMat(vertMats, map.IndexOf(f.Vertex1), mi);
                        TagVertMat(vertMats, map.IndexOf(f.Vertex2), mi);
                        TagVertMat(vertMats, map.IndexOf(f.Vertex3), mi);
                    }
                }

                int b0 = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0;
                int affected = 0;
                double weightSum = 0;
                var aabb = new AabbAcc();
                var samples = new List<int>(sampleLimit);
                var matCounts = new Dictionary<int, int>();

                for (int i = 0; i < pmx.Vertex.Count; i++)
                {
                    var v = pmx.Vertex[i];
                    float w = SelectionTransformHandlers.GetVertexBoneWeight(v, bone);
                    if (w < minWeight) continue;

                    affected++;
                    weightSum += w;
                    aabb.Include(v.Position);
                    if (samples.Count < sampleLimit) samples.Add(i);

                    if (w >= 0.9999f) b4++;
                    else if (w >= 0.75f) b3++;
                    else if (w >= 0.50f) b2++;
                    else if (w >= 0.25f) b1++;
                    else b0++;

                    var ms = vertMats[i];
                    if (ms != null)
                    {
                        for (int k = 0; k < ms.Count; k++)
                        {
                            int mi = ms[k];
                            matCounts[mi] = matCounts.ContainsKey(mi) ? matCounts[mi] + 1 : 1;
                        }
                    }
                }

                var perMat = new List<Dictionary<string, object>>();
                foreach (var kv in matCounts)
                {
                    perMat.Add(new Dictionary<string, object>
                    {
                        ["materialIndex"] = kv.Key,
                        ["materialName"] = pmx.Material[kv.Key].Name ?? "",
                        ["vertexCount"] = kv.Value
                    });
                }
                perMat.Sort((a, b) => ((int)b["vertexCount"]).CompareTo((int)a["vertexCount"]));

                return new Dictionary<string, object>
                {
                    ["mode"] = "by_bone",
                    ["boneIndex"] = bi,
                    ["boneName"] = bone.Name ?? "",
                    ["minWeight"] = minWeight,
                    ["affectedVertexCount"] = affected,
                    ["weightSum"] = weightSum,
                    ["histogram"] = new Dictionary<string, object>
                    {
                        ["0_to_0.25"] = b0,
                        ["0.25_to_0.5"] = b1,
                        ["0.5_to_0.75"] = b2,
                        ["0.75_to_1.0"] = b3,
                        ["1.0"] = b4
                    },
                    ["bounds"] = aabb.ToDict(),
                    ["materials"] = perMat,
                    ["sampleVertexIndices"] = samples
                };
            }

            if (mode == "by_material" || mode == "by_selection")
            {
                var targetVerts = new HashSet<int>();
                int matIdx = -1;
                string matName = "";

                if (mode == "by_material")
                {
                    if (target == null)
                        throw new BridgeException("INVALID_PARAMS", "mode='by_material' requires 'target' (material index or name).");
                    matIdx = map.ResolveMaterial(target, true);
                    var m = pmx.Material[matIdx];
                    matName = m.Name ?? "";
                    for (int fi = 0; fi < m.Faces.Count; fi++)
                    {
                        var f = m.Faces[fi];
                        int i1 = map.IndexOf(f.Vertex1); if (i1 >= 0) targetVerts.Add(i1);
                        int i2 = map.IndexOf(f.Vertex2); if (i2 >= 0) targetVerts.Add(i2);
                        int i3 = map.IndexOf(f.Vertex3); if (i3 >= 0) targetVerts.Add(i3);
                    }
                }
                else
                {
                    var selV = SelectionTransformHandlers.GetSelectedIndices(ctx, "vertex");
                    for (int i = 0; i < selV.Length; i++)
                    {
                        if (selV[i] >= 0 && selV[i] < pmx.Vertex.Count)
                            targetVerts.Add(selV[i]);
                    }
                }

                var boneVertCount = new Dictionary<int, int>();
                var boneWeightSum = new Dictionary<int, double>();
                var weightTypes = new Dictionary<string, int>
                {
                    ["BDEF1"] = 0, ["BDEF2"] = 0, ["BDEF4"] = 0, ["SDEF"] = 0, ["QDEF"] = 0
                };
                int unnormalized = 0;

                foreach (int vi in targetVerts)
                {
                    var v = pmx.Vertex[vi];
                    string wt = GetWeightType(v);
                    weightTypes[wt] = weightTypes.ContainsKey(wt) ? weightTypes[wt] + 1 : 1;

                    float sum = GetWeightSum(v);
                    if (Math.Abs(sum - 1f) > eps) unnormalized++;

                    var seenBones = new HashSet<int>();
                    AccumBoneWeight(map, v.Bone1, v.Weight1, minWeight, seenBones, boneVertCount, boneWeightSum);
                    AccumBoneWeight(map, v.Bone2, v.Weight2, minWeight, seenBones, boneVertCount, boneWeightSum);
                    AccumBoneWeight(map, v.Bone3, v.Weight3, minWeight, seenBones, boneVertCount, boneWeightSum);
                    AccumBoneWeight(map, v.Bone4, v.Weight4, minWeight, seenBones, boneVertCount, boneWeightSum);
                }

                var driving = new List<Dictionary<string, object>>(boneVertCount.Count);
                foreach (var kv in boneVertCount)
                {
                    driving.Add(new Dictionary<string, object>
                    {
                        ["boneIndex"] = kv.Key,
                        ["boneName"] = kv.Key >= 0 && kv.Key < pmx.Bone.Count ? (pmx.Bone[kv.Key].Name ?? "") : "",
                        ["vertexCount"] = kv.Value,
                        ["weightSum"] = Math.Round(boneWeightSum[kv.Key], 4)
                    });
                }
                driving.Sort((a, b) => ((int)b["vertexCount"]).CompareTo((int)a["vertexCount"]));

                var res = new Dictionary<string, object>
                {
                    ["mode"] = mode,
                    ["vertexCount"] = targetVerts.Count,
                    ["unnormalizedCount"] = unnormalized,
                    ["weightTypes"] = weightTypes,
                    ["drivingBoneCount"] = driving.Count,
                    ["drivingBones"] = driving
                };
                if (mode == "by_material")
                {
                    res["materialIndex"] = matIdx;
                    res["materialName"] = matName;
                }
                return res;
            }

            if (mode == "unnormalized")
            {
                int count = 0;
                float maxDev = 0f;
                var samples = new List<Dictionary<string, object>>(sampleLimit);
                for (int i = 0; i < pmx.Vertex.Count; i++)
                {
                    var v = pmx.Vertex[i];
                    float sum = GetWeightSum(v);
                    float dev = Math.Abs(sum - 1f);
                    if (dev > eps || float.IsNaN(sum))
                    {
                        count++;
                        if (!float.IsNaN(dev) && dev > maxDev) maxDev = dev;
                        if (samples.Count < sampleLimit)
                        {
                            samples.Add(new Dictionary<string, object>
                            {
                                ["index"] = i,
                                ["sum"] = JsonCodec.SanitizeFloat(sum),
                                ["weights"] = new[] { JsonCodec.SanitizeFloat(v.Weight1), JsonCodec.SanitizeFloat(v.Weight2), JsonCodec.SanitizeFloat(v.Weight3), JsonCodec.SanitizeFloat(v.Weight4) }
                            });
                        }
                    }
                }

                return new Dictionary<string, object>
                {
                    ["mode"] = "unnormalized",
                    ["eps"] = eps,
                    ["totalVertices"] = pmx.Vertex.Count,
                    ["unnormalizedCount"] = count,
                    ["maxDeviation"] = maxDev,
                    ["samples"] = samples
                };
            }

            throw new BridgeException("INVALID_PARAMS", "Unknown weights mode '" + mode + "'.");
        }

        private static Dictionary<string, object> QueryMorphImpact(IPXPmx pmx, JsonArgs args)
        {
            var map = PmxIndexMap.Build(pmx);
            object morphKey = args.GetRaw("morph");
            int limit = Math.Max(1, Math.Min(200, args.GetInt("limit", 20)));

            // Build vertex -> material index map only if needed
            List<int>[] vertMats = null;
            Func<List<int>[]> getVertMats = () =>
            {
                if (vertMats == null)
                {
                    vertMats = new List<int>[pmx.Vertex.Count];
                    for (int mi = 0; mi < pmx.Material.Count; mi++)
                    {
                        var faces = pmx.Material[mi].Faces;
                        for (int fi = 0; fi < faces.Count; fi++)
                        {
                            var f = faces[fi];
                            TagVertMat(vertMats, map.IndexOf(f.Vertex1), mi);
                            TagVertMat(vertMats, map.IndexOf(f.Vertex2), mi);
                            TagVertMat(vertMats, map.IndexOf(f.Vertex3), mi);
                        }
                    }
                }
                return vertMats;
            };

            if (morphKey != null)
            {
                int idx = map.ResolveMorph(morphKey, true);
                return AnalyzeSingleMorph(pmx, map, idx, getVertMats);
            }

            // Summary mode: top-N morphs sorted by offsetCount descending
            var order = new List<int>(pmx.Morph.Count);
            for (int i = 0; i < pmx.Morph.Count; i++) order.Add(i);
            order.Sort((a, b) => pmx.Morph[b].Offsets.Count.CompareTo(pmx.Morph[a].Offsets.Count));

            int take = Math.Min(limit, order.Count);
            var items = new List<Dictionary<string, object>>(take);
            for (int i = 0; i < take; i++)
            {
                items.Add(AnalyzeSingleMorph(pmx, map, order[i], getVertMats));
            }

            return new Dictionary<string, object>
            {
                ["totalMorphs"] = pmx.Morph.Count,
                ["returned"] = items.Count,
                ["items"] = items
            };
        }

        private static Dictionary<string, object> AnalyzeSingleMorph(IPXPmx pmx, PmxIndexMap map, int idx, Func<List<int>[]> getVertMats)
        {
            var mo = pmx.Morph[idx];
            var mags = new List<float>();
            var aabb = new AabbAcc();
            var affectedMatSet = new HashSet<int>();
            int vCount = 0, bCount = 0, mCount = 0, gCount = 0, rbCount = 0;

            for (int i = 0; i < mo.Offsets.Count; i++)
            {
                var off = mo.Offsets[i];
                if (off is IPXVertexMorphOffset vmo)
                {
                    vCount++;
                    if (vmo.Offset != null) mags.Add(vmo.Offset.Length());
                    int vi = map.IndexOf(vmo.Vertex);
                    if (vi >= 0)
                    {
                        aabb.Include(vmo.Vertex.Position);
                        var vm = getVertMats()[vi];
                        if (vm != null) for (int k = 0; k < vm.Count; k++) affectedMatSet.Add(vm[k]);
                    }
                }
                else if (off is IPXUVMorphOffset uvmo)
                {
                    vCount++;
                    if (uvmo.Offset != null) mags.Add(uvmo.Offset.Length());
                    int vi = map.IndexOf(uvmo.Vertex);
                    if (vi >= 0)
                    {
                        aabb.Include(uvmo.Vertex.Position);
                        var vm = getVertMats()[vi];
                        if (vm != null) for (int k = 0; k < vm.Count; k++) affectedMatSet.Add(vm[k]);
                    }
                }
                else if (off is IPXBoneMorphOffset bmo)
                {
                    bCount++;
                    if (bmo.Translation != null) mags.Add(bmo.Translation.Length());
                    if (bmo.Bone != null) aabb.Include(bmo.Bone.Position);
                }
                else if (off is IPXMaterialMorphOffset mmo)
                {
                    mCount++;
                    int mi = map.IndexOf(mmo.Material);
                    if (mi >= 0) affectedMatSet.Add(mi);
                }
                else if (off is IPXGroupMorphOffset)
                {
                    gCount++;
                }
                else if (off is IPXImpulseMorphOffset)
                {
                    rbCount++;
                }
            }

            Dictionary<string, object> stats = null;
            if (mags.Count > 0)
            {
                mags.Sort();
                double sum = 0;
                for (int i = 0; i < mags.Count; i++) sum += mags[i];
                int p95Idx = Math.Min(mags.Count - 1, (int)Math.Floor(0.95 * (mags.Count - 1)));
                stats = new Dictionary<string, object>
                {
                    ["min"] = JsonCodec.SanitizeFloat(mags[0]),
                    ["max"] = JsonCodec.SanitizeFloat(mags[mags.Count - 1]),
                    ["mean"] = JsonCodec.SanitizeDouble(sum / mags.Count),
                    ["p95"] = JsonCodec.SanitizeFloat(mags[p95Idx])
                };
            }

            var matList = new List<Dictionary<string, object>>();
            foreach (int mi in affectedMatSet)
            {
                matList.Add(new Dictionary<string, object>
                {
                    ["index"] = mi,
                    ["name"] = pmx.Material[mi].Name ?? ""
                });
            }

            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["name"] = mo.Name ?? "",
                ["nameE"] = mo.NameE ?? "",
                ["panel"] = mo.Panel,
                ["kind"] = mo.Kind.ToString(),
                ["offsetCount"] = mo.Offsets.Count,
                ["affectedVertices"] = vCount,
                ["affectedBones"] = bCount,
                ["affectedMaterialsCount"] = mCount > 0 ? mCount : matList.Count,
                ["affectedGroups"] = gCount,
                ["affectedBodies"] = rbCount,
                ["displacement"] = stats,
                ["bounds"] = aabb.Valid ? aabb.ToDict() : null,
                ["materials"] = matList
            };
        }

        private static Dictionary<string, object> QueryPhysicsGraph(IPXPmx pmx, JsonArgs args)
        {
            var map = PmxIndexMap.Build(pmx);
            object rootBoneKey = args.GetRaw("rootBone");
            object bodyKey = args.GetRaw("body");
            bool includeOrphans = args.GetBool("includeOrphans", true);

            bool hasRootBone = rootBoneKey != null && !(rootBoneKey is string rbs && string.IsNullOrWhiteSpace(rbs));
            bool hasBodyFilter = bodyKey != null && !(bodyKey is string bks && string.IsNullOrWhiteSpace(bks));
            bool isFiltered = hasRootBone || hasBodyFilter;

            HashSet<int> allowedBones = null;
            if (hasRootBone)
            {
                int rootIdx = map.ResolveBone(rootBoneKey, true);
                allowedBones = CollectSubtreeBones(pmx, map, rootIdx);
            }

            int targetBodyIdx = -1;
            if (hasBodyFilter)
            {
                targetBodyIdx = map.ResolveBody(bodyKey, true);
            }

            int bc = pmx.Body.Count;
            int jc = pmx.Joint.Count;
            var bodyInScope = new bool[bc];
            int scopedBodyCount = 0;
            var orphanBodies = new List<Dictionary<string, object>>();
            var distanceAnomalies = new List<Dictionary<string, object>>();
            var groupCounts = new int[16];
            var groupPassMasks = new int[16];

            for (int i = 0; i < bc; i++)
            {
                var rb = pmx.Body[i];
                int boneIdx = map.IndexOf(rb.Bone);

                if (allowedBones != null && (boneIdx < 0 || !allowedBones.Contains(boneIdx)))
                    continue;
                if (hasBodyFilter && i != targetBodyIdx)
                    continue;

                bodyInScope[i] = true;
                scopedBodyCount++;

                if (rb.Group >= 0 && rb.Group < 16)
                {
                    groupCounts[rb.Group]++;
                    if (rb.PassGroup != null)
                    {
                        int mask = 0;
                        for (int g = 0; g < 16 && g < rb.PassGroup.Length; g++)
                        {
                            if (rb.PassGroup[g]) mask |= (1 << g);
                        }
                        groupPassMasks[rb.Group] |= mask;
                    }
                }

                if (boneIdx < 0)
                {
                    if (includeOrphans)
                    {
                        orphanBodies.Add(new Dictionary<string, object>
                        {
                            ["index"] = i,
                            ["name"] = rb.Name ?? "",
                            ["boneIndex"] = boneIdx,
                            ["mode"] = rb.Mode.ToString()
                        });
                    }
                }
                else
                {
                    var bPos = pmx.Bone[boneIdx].Position;
                    var rPos = rb.Position;
                    if (bPos != null && rPos != null && !IsBadV3(bPos) && !IsBadV3(rPos))
                    {
                        double dx = rPos.X - bPos.X;
                        double dy = rPos.Y - bPos.Y;
                        double dz = rPos.Z - bPos.Z;
                        double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                        double sz = rb.BoxSize != null
                            ? Math.Max(rb.BoxSize.X, Math.Max(rb.BoxSize.Y, rb.BoxSize.Z))
                            : 1.0;
                        if (dist > Math.Max(3.0, sz * 4.0))
                        {
                            distanceAnomalies.Add(new Dictionary<string, object>
                            {
                                ["bodyIndex"] = i,
                                ["bodyName"] = rb.Name ?? "",
                                ["boneIndex"] = boneIdx,
                                ["boneName"] = pmx.Bone[boneIdx].Name ?? "",
                                ["distance"] = Math.Round(dist, 4)
                            });
                        }
                    }
                }
            }

            // Build adjacency strictly over in-scope bodies via internal joints.
            // Never mutate bodyInScope during joint classification so external bodies never bleed into subtree chains.
            var adj = new List<int>[bc];
            var bodyJoints = new List<int>[bc];
            for (int i = 0; i < bc; i++)
            {
                adj[i] = new List<int>();
                bodyJoints[i] = new List<int>();
            }

            int internalJointCount = 0;
            int scopedOrphanJointCount = 0;
            var crossSubtreeJoints = new List<Dictionary<string, object>>();
            var orphanJoints = new List<Dictionary<string, object>>();

            for (int ji = 0; ji < jc; ji++)
            {
                var j = pmx.Joint[ji];
                int a = map.IndexOf(j.BodyA);
                int b = map.IndexOf(j.BodyB);
                bool validA = a >= 0 && a < bc;
                bool validB = b >= 0 && b < bc;

                if (!validA || !validB)
                {
                    bool touchesScope = !isFiltered || (validA && bodyInScope[a]) || (validB && bodyInScope[b]);
                    if (touchesScope)
                    {
                        scopedOrphanJointCount++;
                        if (includeOrphans)
                        {
                            orphanJoints.Add(new Dictionary<string, object>
                            {
                                ["index"] = ji,
                                ["name"] = j.Name ?? "",
                                ["bodyA"] = a,
                                ["bodyB"] = b
                            });
                        }
                    }
                    continue;
                }

                bool inA = bodyInScope[a];
                bool inB = bodyInScope[b];
                if (inA && inB)
                {
                    internalJointCount++;
                    adj[a].Add(b);
                    adj[b].Add(a);
                    bodyJoints[a].Add(ji);
                    bodyJoints[b].Add(ji);
                }
                else if (inA || inB)
                {
                    crossSubtreeJoints.Add(new Dictionary<string, object>
                    {
                        ["index"] = ji,
                        ["name"] = j.Name ?? "",
                        ["bodyA"] = a,
                        ["bodyAName"] = pmx.Body[a].Name ?? "",
                        ["bodyAInScope"] = inA,
                        ["bodyB"] = b,
                        ["bodyBName"] = pmx.Body[b].Name ?? "",
                        ["bodyBInScope"] = inB
                    });
                }
            }

            // Connected components over in-scope bodies via internal joints
            var visited = new bool[bc];
            var chains = new List<Dictionary<string, object>>();
            for (int i = 0; i < bc; i++)
            {
                if (!bodyInScope[i] || visited[i]) continue;
                var compBodies = new List<int>();
                var compJointSet = new HashSet<int>();
                var compBoneSet = new HashSet<int>();
                var q = new Queue<int>();
                visited[i] = true;
                q.Enqueue(i);

                while (q.Count > 0)
                {
                    int cur = q.Dequeue();
                    compBodies.Add(cur);
                    int bi = map.IndexOf(pmx.Body[cur].Bone);
                    if (bi >= 0) compBoneSet.Add(bi);
                    foreach (int ji in bodyJoints[cur]) compJointSet.Add(ji);
                    foreach (int nb in adj[cur])
                    {
                        if (!visited[nb])
                        {
                            visited[nb] = true;
                            q.Enqueue(nb);
                        }
                    }
                }

                // Omit standalone Static colliders from dynamic chains unless user explicitly filtered to a single body
                if (!hasBodyFilter && compBodies.Count == 1 && compJointSet.Count == 0 && pmx.Body[compBodies[0]].Mode == BodyMode.Static)
                    continue;

                var bodyList = new List<Dictionary<string, object>>(compBodies.Count);
                for (int k = 0; k < compBodies.Count; k++)
                {
                    var rb = pmx.Body[compBodies[k]];
                    bodyList.Add(new Dictionary<string, object>
                    {
                        ["index"] = compBodies[k],
                        ["name"] = rb.Name ?? "",
                        ["boneIndex"] = map.IndexOf(rb.Bone),
                        ["boneName"] = rb.Bone?.Name ?? "",
                        ["mode"] = rb.Mode.ToString()
                    });
                }

                var jointIndices = new List<int>(compJointSet);
                jointIndices.Sort();

                chains.Add(new Dictionary<string, object>
                {
                    ["chainId"] = 0,
                    ["bodyCount"] = compBodies.Count,
                    ["jointCount"] = jointIndices.Count,
                    ["boneCount"] = compBoneSet.Count,
                    ["bodies"] = bodyList,
                    ["jointIndices"] = jointIndices
                });
            }
            chains.Sort((a, b) =>
            {
                int cmp = ((int)b["bodyCount"]).CompareTo((int)a["bodyCount"]);
                if (cmp != 0) return cmp;
                cmp = ((int)b["jointCount"]).CompareTo((int)a["jointCount"]);
                if (cmp != 0) return cmp;
                var aBodies = a["bodies"] as List<Dictionary<string, object>>;
                var bBodies = b["bodies"] as List<Dictionary<string, object>>;
                int aFirst = (aBodies != null && aBodies.Count > 0) ? (int)aBodies[0]["index"] : int.MaxValue;
                int bFirst = (bBodies != null && bBodies.Count > 0) ? (int)bBodies[0]["index"] : int.MaxValue;
                return aFirst.CompareTo(bFirst);
            });
            for (int i = 0; i < chains.Count; i++)
                chains[i]["chainId"] = i;

            var groupSummary = new List<Dictionary<string, object>>();
            for (int g = 0; g < 16; g++)
            {
                if (groupCounts[g] == 0) continue;
                groupSummary.Add(new Dictionary<string, object>
                {
                    ["group"] = g,
                    ["bodyCount"] = groupCounts[g],
                    ["passMaskHex"] = "0x" + groupPassMasks[g].ToString("X4")
                });
            }

            int scopedJointCount = internalJointCount + crossSubtreeJoints.Count + scopedOrphanJointCount;
            var result = new Dictionary<string, object>
            {
                ["filtered"] = isFiltered,
                ["bodyCount"] = scopedBodyCount,
                ["jointCount"] = scopedJointCount,
                ["totalBodies"] = scopedBodyCount,
                ["totalJoints"] = scopedJointCount,
                ["internalJointCount"] = internalJointCount,
                ["crossSubtreeJointCount"] = crossSubtreeJoints.Count,
                ["crossSubtreeJoints"] = crossSubtreeJoints,
                ["modelTotals"] = new Dictionary<string, object>
                {
                    ["bodies"] = bc,
                    ["joints"] = jc
                },
                ["chainCount"] = chains.Count,
                ["chains"] = chains,
                ["collisionGroups"] = groupSummary,
                ["distanceAnomalies"] = distanceAnomalies
            };
            if (includeOrphans)
            {
                result["orphanBodies"] = orphanBodies;
                result["orphanJoints"] = orphanJoints;
            }
            return result;
        }

        private static Dictionary<string, object> QueryAssets(BridgeContext ctx, IPXPmx pmx, JsonArgs args)
        {
            bool scanUnused = args.GetBool("scanUnused", true);
            string currentPath = ctx.Connector?.Pmx?.CurrentPath ?? pmx.FilePath ?? "";
            string baseDir = !string.IsNullOrWhiteSpace(currentPath) ? Path.GetDirectoryName(currentPath) : null;

            var assetMap = new Dictionary<string, AssetEntry>(StringComparer.OrdinalIgnoreCase);
            var referencedFullPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string, string, int, string> register = (rawPath, kind, matIdx, matName) =>
            {
                if (string.IsNullOrWhiteSpace(rawPath)) return;
                string norm = rawPath.Trim().Replace('/', '\\');
                string key = kind + "::" + norm;
                if (!assetMap.TryGetValue(key, out AssetEntry entry))
                {
                    string resolved = null;
                    bool exists = false;
                    long? sizeBytes = null;
                    bool isBuiltinToon = kind == "toon" && BuiltinToons.Contains(Path.GetFileName(norm));

                    if (Path.IsPathRooted(norm))
                    {
                        resolved = norm;
                    }
                    else if (!string.IsNullOrEmpty(baseDir))
                    {
                        try { resolved = Path.GetFullPath(Path.Combine(baseDir, norm)); }
                        catch { resolved = Path.Combine(baseDir, norm); }
                    }

                    if (!string.IsNullOrEmpty(resolved) && File.Exists(resolved))
                    {
                        exists = true;
                        sizeBytes = new FileInfo(resolved).Length;
                        referencedFullPaths.Add(resolved);
                    }
                    else if (isBuiltinToon)
                    {
                        exists = true; // built-in MMD shared toon
                    }

                    entry = new AssetEntry
                    {
                        Path = norm,
                        ResolvedPath = resolved ?? "",
                        Kind = kind,
                        Exists = exists,
                        IsBuiltinToon = isBuiltinToon,
                        SizeBytes = sizeBytes,
                        UsedBy = new List<Dictionary<string, object>>()
                    };
                    assetMap[key] = entry;
                }
                entry.UsedBy.Add(new Dictionary<string, object> { ["index"] = matIdx, ["name"] = matName ?? "" });
            };

            for (int mi = 0; mi < pmx.Material.Count; mi++)
            {
                var m = pmx.Material[mi];
                register(m.Tex, "tex", mi, m.Name);
                register(m.Toon, "toon", mi, m.Name);
                register(m.Sphere, "sphere", mi, m.Name);
            }

            var assets = new List<Dictionary<string, object>>(assetMap.Count);
            var missing = new List<Dictionary<string, object>>();
            foreach (var entry in assetMap.Values)
            {
                var d = new Dictionary<string, object>
                {
                    ["path"] = entry.Path,
                    ["resolvedPath"] = entry.ResolvedPath,
                    ["kind"] = entry.Kind,
                    ["exists"] = entry.Exists,
                    ["sizeBytes"] = entry.SizeBytes,
                    ["usedByMaterials"] = entry.UsedBy
                };
                if (entry.IsBuiltinToon) d["isBuiltinToon"] = true;
                assets.Add(d);
                if (!entry.Exists) missing.Add(d);
            }

            var unused = new List<string>();
            if (scanUnused && !string.IsNullOrEmpty(baseDir) && Directory.Exists(baseDir))
            {
                try
                {
                    foreach (var file in Directory.EnumerateFiles(baseDir, "*.*", SearchOption.AllDirectories))
                    {
                        if (unused.Count >= 200) break;
                        string ext = Path.GetExtension(file);
                        if (!ImageExtensions.Contains(ext)) continue;
                        string full = Path.GetFullPath(file);
                        if (!referencedFullPaths.Contains(full))
                        {
                            string rel = full.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase)
                                ? full.Substring(baseDir.Length).TrimStart('\\', '/')
                                : full;
                            unused.Add(rel);
                        }
                    }
                }
                catch { }
            }

            return new Dictionary<string, object>
            {
                ["modelDirectory"] = baseDir ?? "",
                ["assetCount"] = assets.Count,
                ["missingCount"] = missing.Count,
                ["unusedCount"] = unused.Count,
                ["assets"] = assets,
                ["missingAssets"] = missing,
                ["unusedFiles"] = unused
            };
        }

        // =====================================================================
        // L3 — query.diagnostics (PmxAnalyzeData 55+ checks + math + plugins)
        // =====================================================================

        internal static Dictionary<string, object> RunDiagnosticsCore(BridgeContext ctx, IPXPmx pmx, JsonArgs args)
        {
            string sevFilter = (args.GetString("severity", "all") ?? "all").Trim().ToLowerInvariant();
            string catFilter = args.GetString("category");
            if (!string.IsNullOrWhiteSpace(catFilter)) catFilter = catFilter.Trim().ToLowerInvariant();
            int maxSamples = Math.Max(0, Math.Min(200, args.GetInt("maxSamples", 20)));
            bool runPluginCheckers = args.GetBool("runPluginCheckers", true);

            var allChecks = new List<Dictionary<string, object>>();

            // 1. Official PmxAnalyzeData (55+ checks)
            var analyze = ctx.Reflection.RunPmxAnalyze(ctx.MainForm);
            if (analyze != null)
            {
                foreach (var kv in analyze)
                {
                    var item = ConvertAnalyzeProperty(kv.Key, kv.Value, maxSamples);
                    if (item != null) allChecks.Add(item);
                }
            }

            // 2. Direct math checks (NaN/Inf coordinates, degenerate triangles, unnormalized weights)
            AddMathDiagnostics(pmx, maxSamples, allChecks);

            // 3. Installed IPECheckerPlugin validators
            if (runPluginCheckers)
            {
                string checkerOut = ctx.Reflection.RunPluginCheckers(ctx.MainForm, false, true, true);
                if (!string.IsNullOrWhiteSpace(checkerOut))
                {
                    var lines = checkerOut.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string line = lines[i].Trim();
                        if (string.IsNullOrEmpty(line)) continue;
                        string sev = line.StartsWith("×") ? "error" : (line.StartsWith("△") ? "warning" : "info");
                        allChecks.Add(new Dictionary<string, object>
                        {
                            ["id"] = "plugin_checker_" + i,
                            ["severity"] = sev,
                            ["category"] = "plugin",
                            ["count"] = 1,
                            ["message"] = line,
                            ["sampleIndices"] = new int[0]
                        });
                    }
                }
            }

            // Sort errors -> warnings -> infos, then by count desc
            allChecks.Sort((a, b) =>
            {
                int sa = SeverityRank(a["severity"].ToString());
                int sb = SeverityRank(b["severity"].ToString());
                if (sa != sb) return sa.CompareTo(sb);
                return ((int)b["count"]).CompareTo((int)a["count"]);
            });

            int errors = 0, warnings = 0, infos = 0;
            var filtered = new List<Dictionary<string, object>>();
            for (int i = 0; i < allChecks.Count; i++)
            {
                var c = allChecks[i];
                string s = c["severity"].ToString();
                if (s == "error") errors++;
                else if (s == "warning") warnings++;
                else infos++;

                if (sevFilter != "all" && s != sevFilter) continue;
                if (!string.IsNullOrEmpty(catFilter) && !string.Equals(c["category"].ToString(), catFilter, StringComparison.OrdinalIgnoreCase)) continue;
                filtered.Add(c);
            }

            return new Dictionary<string, object>
            {
                ["summary"] = new Dictionary<string, object>
                {
                    ["errors"] = errors,
                    ["warnings"] = warnings,
                    ["infos"] = infos,
                    ["totalChecksTriggered"] = allChecks.Count
                },
                ["checks"] = filtered
            };
        }

        private static Dictionary<string, object> ConvertAnalyzeProperty(string propName, object value, int maxSamples)
        {
            if (value == null) return null;

            int count = 0;
            int[] samples = new int[0];

            if (value is bool b)
            {
                if (!b) return null;
                count = 1;
            }
            else if (value is int n)
            {
                if (n <= 0) return null;
                count = n;
            }
            else if (value is int[] arr)
            {
                if (arr.Length == 0) return null;
                count = arr.Length;
                int take = Math.Min(maxSamples, arr.Length);
                samples = new int[take];
                Array.Copy(arr, samples, take);
            }
            else
            {
                return null;
            }

            ClassifyAnalyzeProperty(propName, out string severity, out string category, out string message);
            return new Dictionary<string, object>
            {
                ["id"] = "pe." + propName,
                ["severity"] = severity,
                ["category"] = category,
                ["count"] = count,
                ["message"] = message + " (" + count + ")",
                ["sampleIndices"] = samples
            };
        }

        private static void ClassifyAnalyzeProperty(string propName, out string severity, out string category, out string message)
        {
            string lower = propName.ToLowerInvariant();
            message = propName;

            if (lower.Contains("nameempty") || lower.Contains("namedupli") || lower.Contains("modelnameempty") || lower.Contains("commentempty"))
            {
                category = "naming";
                severity = lower.Contains("dupli") ? "warning" : "info";
                return;
            }
            if (lower.Contains("softbody"))
            {
                category = "physics";
                severity = lower.Contains("null") || lower.Contains("bad") ? "error" : "warning";
                return;
            }
            if (lower.Contains("joint") || lower.Contains("body"))
            {
                category = "physics";
                severity = lower.Contains("null") ? "error" : "warning";
                return;
            }
            if (lower.Contains("node") || lower.Contains("systemnode") || lower.Contains("expnode"))
            {
                category = "display";
                severity = lower.Contains("illegal") || lower.Contains("null") ? "error" : "warning";
                return;
            }
            if (lower.Contains("morph"))
            {
                category = "morph";
                severity = lower.Contains("illegal") || lower.Contains("null") ? "error" : "warning";
                return;
            }
            if (lower.Contains("bone") || lower.Contains("ik"))
            {
                category = "bone";
                severity = (lower.Contains("illegal") || lower.Contains("null") || lower.Contains("zero")) ? "error" : "warning";
                return;
            }
            if (lower.Contains("material") || lower.Contains("tex") || lower.Contains("toon") || lower.Contains("sphere"))
            {
                category = "material";
                severity = lower.Contains("invalid") ? "error" : "warning";
                return;
            }

            category = "mesh";
            severity = (lower.Contains("bad") || lower.Contains("invalid")) ? "error" : "warning";
        }

        private static void AddMathDiagnostics(IPXPmx pmx, int maxSamples, List<Dictionary<string, object>> checks)
        {
            var nanVerts = new List<int>();
            var unnormWeights = new List<int>();
            for (int i = 0; i < pmx.Vertex.Count; i++)
            {
                var v = pmx.Vertex[i];
                if (IsBadV3(v.Position) || IsBadV3(v.Normal))
                    nanVerts.Add(i);

                float sum = GetWeightSum(v);
                if (float.IsNaN(sum) || Math.Abs(sum - 1f) > 1e-3f)
                    unnormWeights.Add(i);
            }

            if (nanVerts.Count > 0)
            {
                checks.Add(new Dictionary<string, object>
                {
                    ["id"] = "math.nan_vertex",
                    ["severity"] = "error",
                    ["category"] = "mesh",
                    ["count"] = nanVerts.Count,
                    ["message"] = "Vertices with NaN or Infinity position/normal (" + nanVerts.Count + ")",
                    ["sampleIndices"] = TakeSamples(nanVerts, maxSamples)
                });
            }

            if (unnormWeights.Count > 0)
            {
                checks.Add(new Dictionary<string, object>
                {
                    ["id"] = "math.unnormalized_weights",
                    ["severity"] = "warning",
                    ["category"] = "mesh",
                    ["count"] = unnormWeights.Count,
                    ["message"] = "Vertices with bone weight sum != 1.0 (" + unnormWeights.Count + ")",
                    ["sampleIndices"] = TakeSamples(unnormWeights, maxSamples)
                });
            }

            // Unified double-precision degenerate-face definition (matches MeshHandlers.FaceDeleteDegenerate
            // and offline TS queryEngine): duplicate vertex reference, non-finite coords, or
            // triangle area 0.5 * |cross| <= 1e-10 (equiv. |cross| <= 2e-10).
            const double DegenerateAreaEpsilon = 1e-10;
            var degenFaces = new List<int>();
            int globalFace = 0;
            for (int mi = 0; mi < pmx.Material.Count; mi++)
            {
                var faces = pmx.Material[mi].Faces;
                for (int fi = 0; fi < faces.Count; fi++, globalFace++)
                {
                    var f = faces[fi];
                    if (f == null || f.Vertex1 == null || f.Vertex2 == null || f.Vertex3 == null ||
                        ReferenceEquals(f.Vertex1, f.Vertex2) || ReferenceEquals(f.Vertex2, f.Vertex3) || ReferenceEquals(f.Vertex1, f.Vertex3))
                    {
                        degenFaces.Add(globalFace);
                        continue;
                    }
                    var p1 = f.Vertex1.Position;
                    var p2 = f.Vertex2.Position;
                    var p3 = f.Vertex3.Position;
                    if (IsBadV3(p1) || IsBadV3(p2) || IsBadV3(p3)) { degenFaces.Add(globalFace); continue; }
                    double ax = (double)p2.X - p1.X, ay = (double)p2.Y - p1.Y, az = (double)p2.Z - p1.Z;
                    double bx = (double)p3.X - p1.X, by = (double)p3.Y - p1.Y, bz = (double)p3.Z - p1.Z;
                    double cx = ay * bz - az * by;
                    double cy = az * bx - ax * bz;
                    double cz = ax * by - ay * bx;
                    double area = 0.5 * Math.Sqrt(cx * cx + cy * cy + cz * cz);
                    if (double.IsNaN(area) || double.IsInfinity(area) || area <= DegenerateAreaEpsilon)
                        degenFaces.Add(globalFace);
                }
            }

            if (degenFaces.Count > 0)
            {
                checks.Add(new Dictionary<string, object>
                {
                    ["id"] = "math.degenerate_faces",
                    ["severity"] = "warning",
                    ["category"] = "mesh",
                    ["count"] = degenFaces.Count,
                    ["message"] = "Zero-area or duplicate-vertex degenerate triangles (" + degenFaces.Count + ")",
                    ["sampleIndices"] = TakeSamples(degenFaces, maxSamples)
                });
            }

            var nanBones = new List<int>();
            for (int i = 0; i < pmx.Bone.Count; i++)
            {
                if (IsBadV3(pmx.Bone[i].Position)) nanBones.Add(i);
            }
            if (nanBones.Count > 0)
            {
                checks.Add(new Dictionary<string, object>
                {
                    ["id"] = "math.nan_bone",
                    ["severity"] = "error",
                    ["category"] = "bone",
                    ["count"] = nanBones.Count,
                    ["message"] = "Bones with NaN or Infinity position (" + nanBones.Count + ")",
                    ["sampleIndices"] = TakeSamples(nanBones, maxSamples)
                });
            }
        }

        // =====================================================================
        // Entity Projectors (compact | standard | full)
        // =====================================================================

        private static Dictionary<string, object> ProjectVertex(IPXVertex v, int index, PmxIndexMap map, string detail)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = index,
                ["position"] = JsonCodec.V3ToArray(v.Position),
                ["weightType"] = GetWeightType(v)
            };
            if (detail == "compact") return d;

            d["normal"] = JsonCodec.V3ToArray(v.Normal);
            d["uv"] = JsonCodec.V2ToArray(v.UV);
            d["edgeScale"] = JsonCodec.SanitizeFloat(v.EdgeScale);
            d["bones"] = new[] { map.IndexOf(v.Bone1), map.IndexOf(v.Bone2), map.IndexOf(v.Bone3), map.IndexOf(v.Bone4) };
            d["weights"] = new[] { JsonCodec.SanitizeFloat(v.Weight1), JsonCodec.SanitizeFloat(v.Weight2), JsonCodec.SanitizeFloat(v.Weight3), JsonCodec.SanitizeFloat(v.Weight4) };

            if (detail == "full")
            {
                d["sdef"] = v.SDEF;
                d["qdef"] = v.QDEF;
                if (v.SDEF)
                {
                    d["sdefC"] = JsonCodec.V3ToArray(v.SDEF_C);
                    d["sdefR0"] = JsonCodec.V3ToArray(v.SDEF_R0);
                    d["sdefR1"] = JsonCodec.V3ToArray(v.SDEF_R1);
                }
                d["uva1"] = JsonCodec.V4ToArray(v.UVA1);
                d["uva2"] = JsonCodec.V4ToArray(v.UVA2);
                d["uva3"] = JsonCodec.V4ToArray(v.UVA3);
                d["uva4"] = JsonCodec.V4ToArray(v.UVA4);
            }
            return d;
        }

        private static Dictionary<string, object> ProjectFace(IPXFace f, int index, PmxIndexMap map, string detail)
        {
            map.TryResolveGlobalFaceIndex(index, out int matIdx, out int localIdx);
            var d = new Dictionary<string, object>
            {
                ["index"] = index,
                ["materialIndex"] = matIdx,
                ["vertices"] = new[] { map.IndexOf(f.Vertex1), map.IndexOf(f.Vertex2), map.IndexOf(f.Vertex3) }
            };
            if (detail != "compact")
            {
                d["localIndex"] = localIdx;
                if (matIdx >= 0 && matIdx < map.Pmx.Material.Count)
                    d["materialName"] = map.Pmx.Material[matIdx].Name ?? "";
            }
            return d;
        }

        private static Dictionary<string, object> ProjectMaterial(IPXMaterial m, int index, string detail)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = index,
                ["name"] = m.Name ?? "",
                ["nameE"] = m.NameE ?? "",
                ["faceCount"] = m.Faces.Count,
                ["tex"] = m.Tex ?? ""
            };
            if (detail == "compact") return d;

            d["diffuse"] = JsonCodec.V4ToArray(m.Diffuse);
            d["specular"] = JsonCodec.V3ToArray(m.Specular);
            d["power"] = JsonCodec.SanitizeFloat(m.Power);
            d["ambient"] = JsonCodec.V3ToArray(m.Ambient);
            d["bothDraw"] = m.BothDraw;
            d["edge"] = m.Edge;
            d["edgeSize"] = JsonCodec.SanitizeFloat(m.EdgeSize);
            d["toon"] = m.Toon ?? "";
            d["sphere"] = m.Sphere ?? "";
            d["sphereMode"] = m.SphereMode.ToString();

            if (detail == "full")
            {
                d["shadow"] = m.Shadow;
                d["selfShadowMap"] = m.SelfShadowMap;
                d["selfShadow"] = m.SelfShadow;
                d["vertexColor"] = m.VertexColor;
                d["primitiveType"] = m.PrimitiveType.ToString();
                d["edgeColor"] = JsonCodec.V4ToArray(m.EdgeColor);
                d["memo"] = m.Memo ?? "";
            }
            return d;
        }

        private static Dictionary<string, object> ProjectBone(IPXBone b, int index, PmxIndexMap map, string detail)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = index,
                ["name"] = b.Name ?? "",
                ["nameE"] = b.NameE ?? "",
                ["parentIndex"] = map.IndexOf(b.Parent),
                ["position"] = JsonCodec.V3ToArray(b.Position),
                ["flags"] = BuildBoneFlagString(b)
            };
            if (detail == "compact") return d;

            d["level"] = b.Level;
            d["isRotation"] = b.IsRotation;
            d["isTranslation"] = b.IsTranslation;
            d["visible"] = b.Visible;
            d["controllable"] = b.Controllable;
            d["isIK"] = b.IsIK;
            d["isAfterPhysics"] = b.IsAfterPhysics;
            d["toBoneIndex"] = map.IndexOf(b.ToBone);
            d["toOffset"] = JsonCodec.V3ToArray(b.ToOffset);

            if (detail == "full")
            {
                d["isAppendRotation"] = b.IsAppendRotation;
                d["isAppendTranslation"] = b.IsAppendTranslation;
                d["isAppendLocal"] = b.IsAppendLocal;
                d["appendParentIndex"] = map.IndexOf(b.AppendParent);
                d["appendRatio"] = JsonCodec.SanitizeFloat(b.AppendRatio);
                d["isFixAxis"] = b.IsFixAxis;
                d["fixAxis"] = JsonCodec.V3ToArray(b.FixAxis);
                d["isLocalFrame"] = b.IsLocalFrame;
                d["isExternal"] = b.IsExternal;
                d["externalKey"] = b.ExternalKey;
                if (b.IsIK && b.IK != null)
                {
                    var links = new List<Dictionary<string, object>>(b.IK.Links.Count);
                    for (int li = 0; li < b.IK.Links.Count; li++)
                    {
                        var l = b.IK.Links[li];
                        links.Add(new Dictionary<string, object>
                        {
                            ["boneIndex"] = map.IndexOf(l.Bone),
                            ["boneName"] = l.Bone?.Name ?? "",
                            ["isLimit"] = l.IsLimit,
                            ["low"] = JsonCodec.V3ToArray(l.Low),
                            ["high"] = JsonCodec.V3ToArray(l.High)
                        });
                    }
                    d["ik"] = new Dictionary<string, object>
                    {
                        ["targetIndex"] = map.IndexOf(b.IK.Target),
                        ["targetName"] = b.IK.Target?.Name ?? "",
                        ["loopCount"] = b.IK.LoopCount,
                        ["angle"] = JsonCodec.SanitizeFloat(b.IK.Angle),
                        ["links"] = links
                    };
                }
            }
            return d;
        }

        private static Dictionary<string, object> ProjectMorph(IPXMorph mo, int index, string detail)
        {
            string pName = (mo.Panel >= 0 && mo.Panel < PanelNames.Length) ? PanelNames[mo.Panel] : mo.Panel.ToString();
            var d = new Dictionary<string, object>
            {
                ["index"] = index,
                ["name"] = mo.Name ?? "",
                ["nameE"] = mo.NameE ?? "",
                ["panel"] = mo.Panel,
                ["panelName"] = pName,
                ["kind"] = mo.Kind.ToString(),
                ["offsetCount"] = mo.Offsets.Count
            };
            return d;
        }

        private static Dictionary<string, object> ProjectDisplay(IPXNode nd, int index, PmxIndexMap map, string detail)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = index,
                ["name"] = nd.Name ?? "",
                ["nameE"] = nd.NameE ?? "",
                ["itemCount"] = nd.Items.Count
            };
            if (detail != "compact")
            {
                int cap = detail == "full" ? nd.Items.Count : Math.Min(50, nd.Items.Count);
                var items = new List<Dictionary<string, object>>(cap);
                for (int i = 0; i < cap; i++)
                {
                    var it = nd.Items[i];
                    if (it.IsBone)
                        items.Add(new Dictionary<string, object> { ["type"] = "bone", ["index"] = map.IndexOf(it.BoneItem?.Bone), ["name"] = it.BoneItem?.Bone?.Name ?? "" });
                    else if (it.IsMorph)
                        items.Add(new Dictionary<string, object> { ["type"] = "morph", ["index"] = map.IndexOf(it.MorphItem?.Morph), ["name"] = it.MorphItem?.Morph?.Name ?? "" });
                }
                d["items"] = items;
            }
            return d;
        }

        private static Dictionary<string, object> ProjectBody(IPXBody rb, int index, PmxIndexMap map, string detail)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = index,
                ["name"] = rb.Name ?? "",
                ["nameE"] = rb.NameE ?? "",
                ["boneIndex"] = map.IndexOf(rb.Bone),
                ["mode"] = rb.Mode.ToString(),
                ["group"] = rb.Group,
                ["boxKind"] = rb.BoxKind.ToString().ToLowerInvariant()
            };
            if (detail == "compact") return d;

            d["boneName"] = rb.Bone?.Name ?? "";
            d["position"] = JsonCodec.V3ToArray(rb.Position);
            d["rotation"] = JsonCodec.V3ToArray(rb.Rotation);
            d["size"] = JsonCodec.V3ToArray(rb.BoxSize);
            d["mass"] = JsonCodec.SanitizeFloat(rb.Mass);

            if (detail == "full")
            {
                d["linearDamping"] = JsonCodec.SanitizeFloat(rb.PositionDamping);
                d["angularDamping"] = JsonCodec.SanitizeFloat(rb.RotationDamping);
                d["restitution"] = JsonCodec.SanitizeFloat(rb.Restitution);
                d["friction"] = JsonCodec.SanitizeFloat(rb.Friction);
                d["nonCollisionMask"] = ComputeNonCollisionMask(rb.PassGroup);
                d["passGroupIndices"] = PassGroupToIndices(rb.PassGroup);
            }
            return d;
        }

        private static Dictionary<string, object> ProjectJoint(IPXJoint j, int index, PmxIndexMap map, string detail)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = index,
                ["name"] = j.Name ?? "",
                ["nameE"] = j.NameE ?? "",
                ["kind"] = j.Kind.ToString(),
                ["bodyA"] = map.IndexOf(j.BodyA),
                ["bodyB"] = map.IndexOf(j.BodyB)
            };
            if (detail == "compact") return d;

            d["bodyAName"] = j.BodyA?.Name ?? "";
            d["bodyBName"] = j.BodyB?.Name ?? "";
            d["position"] = JsonCodec.V3ToArray(j.Position);
            d["rotation"] = JsonCodec.V3ToArray(j.Rotation);
            if (detail == "full")
            {
                d["limitMoveLow"] = JsonCodec.V3ToArray(j.Limit_MoveLow);
                d["limitMoveHigh"] = JsonCodec.V3ToArray(j.Limit_MoveHigh);
                d["limitAngleLow"] = JsonCodec.V3ToArray(j.Limit_AngleLow);
                d["limitAngleHigh"] = JsonCodec.V3ToArray(j.Limit_AngleHigh);
                d["springMove"] = JsonCodec.V3ToArray(j.SpringConst_Move);
                d["springRotate"] = JsonCodec.V3ToArray(j.SpringConst_Rotate);
            }
            return d;
        }

        private static Dictionary<string, object> ProjectSoftBody(IPXSoftBody sb, int index, PmxIndexMap map, string detail)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = index,
                ["name"] = sb.Name ?? "",
                ["nameE"] = sb.NameE ?? "",
                ["shape"] = sb.Shape.ToString(),
                ["materialIndex"] = map.IndexOf(sb.Material),
                ["group"] = sb.Group,
                ["anchorCount"] = sb.Anchors?.Count ?? 0,
                ["pinCount"] = sb.Pins?.Count ?? 0
            };
            if (detail == "compact") return d;

            d["materialName"] = sb.Material?.Name ?? "";
            d["totalMass"] = JsonCodec.SanitizeFloat(sb.TotalMass);
            d["margin"] = JsonCodec.SanitizeFloat(sb.Margin);
            d["aeroModel"] = sb.AeroModel;

            if (detail == "full")
            {
                d["nonCollisionMask"] = ComputeNonCollisionMask(sb.PassGroup);
                d["passGroupIndices"] = PassGroupToIndices(sb.PassGroup);
                d["config"] = new Dictionary<string, object>
                {
                    ["VCF"] = JsonCodec.SanitizeFloat(sb.VCF),
                    ["DP"] = JsonCodec.SanitizeFloat(sb.DP),
                    ["DG"] = JsonCodec.SanitizeFloat(sb.DG),
                    ["LF"] = JsonCodec.SanitizeFloat(sb.LF),
                    ["PR"] = JsonCodec.SanitizeFloat(sb.PR),
                    ["VC"] = JsonCodec.SanitizeFloat(sb.VC),
                    ["DF"] = JsonCodec.SanitizeFloat(sb.DF),
                    ["MT"] = JsonCodec.SanitizeFloat(sb.MT),
                    ["CHR"] = JsonCodec.SanitizeFloat(sb.CHR),
                    ["KHR"] = JsonCodec.SanitizeFloat(sb.KHR),
                    ["SHR"] = JsonCodec.SanitizeFloat(sb.SHR),
                    ["AHR"] = JsonCodec.SanitizeFloat(sb.AHR)
                };
                d["cluster"] = new Dictionary<string, object>
                {
                    ["SRHR_CL"] = JsonCodec.SanitizeFloat(sb.SRHR_CL),
                    ["SKHR_CL"] = JsonCodec.SanitizeFloat(sb.SKHR_CL),
                    ["SSHR_CL"] = JsonCodec.SanitizeFloat(sb.SSHR_CL),
                    ["SR_SPLT_CL"] = JsonCodec.SanitizeFloat(sb.SR_SPLT_CL),
                    ["SK_SPLT_CL"] = JsonCodec.SanitizeFloat(sb.SK_SPLT_CL),
                    ["SS_SPLT_CL"] = JsonCodec.SanitizeFloat(sb.SS_SPLT_CL)
                };
                d["iterations"] = new Dictionary<string, object>
                {
                    ["V_IT"] = sb.V_IT,
                    ["P_IT"] = sb.P_IT,
                    ["D_IT"] = sb.D_IT,
                    ["C_IT"] = sb.C_IT
                };
                d["materialParams"] = new Dictionary<string, object>
                {
                    ["LST"] = JsonCodec.SanitizeFloat(sb.LST),
                    ["AST"] = JsonCodec.SanitizeFloat(sb.AST),
                    ["VST"] = JsonCodec.SanitizeFloat(sb.VST)
                };
                var anchors = new List<Dictionary<string, object>>(sb.Anchors?.Count ?? 0);
                if (sb.Anchors != null)
                {
                    for (int ai = 0; ai < sb.Anchors.Count; ai++)
                    {
                        var a = sb.Anchors[ai];
                        anchors.Add(new Dictionary<string, object>
                        {
                            ["bodyIndex"] = map.IndexOf(a.Body),
                            ["vertexIndex"] = map.IndexOf(a.Vertex),
                            ["isNear"] = a.Near
                        });
                    }
                }
                d["anchors"] = anchors;
                var pins = new List<int>(sb.Pins?.Count ?? 0);
                if (sb.Pins != null)
                {
                    for (int pi = 0; pi < sb.Pins.Count; pi++)
                        pins.Add(map.IndexOf(sb.Pins[pi]));
                }
                d["pins"] = pins.ToArray();
            }
            return d;
        }

        private static int ComputeNonCollisionMask(bool[] passGroup)
        {
            // PMX binary spec (verified in PmxBodyPassGroup.ToFlagBits):
            // bit g == 0 means non-collision (PassGroup[g] == true); bit g == 1 means collision enabled.
            int mask = 0;
            for (int g = 0; g < 16; g++)
            {
                bool pass = passGroup != null && g < passGroup.Length && passGroup[g];
                if (!pass) mask |= (1 << g);
            }
            return mask;
        }

        private static int[] PassGroupToIndices(bool[] passGroup)
        {
            if (passGroup == null) return new int[0];
            var list = new List<int>();
            for (int g = 0; g < 16 && g < passGroup.Length; g++)
            {
                if (passGroup[g]) list.Add(g);
            }
            return list.ToArray();
        }

        // =====================================================================
        // Utility Helpers
        // =====================================================================

        private sealed class AabbAcc
        {
            public float MinX = float.MaxValue, MinY = float.MaxValue, MinZ = float.MaxValue;
            public float MaxX = float.MinValue, MaxY = float.MinValue, MaxZ = float.MinValue;
            public int Count = 0;
            public bool Valid => Count > 0;

            public void Include(V3 p)
            {
                if (p == null || IsBadV3(p)) return;
                if (p.X < MinX) MinX = p.X; if (p.X > MaxX) MaxX = p.X;
                if (p.Y < MinY) MinY = p.Y; if (p.Y > MaxY) MaxY = p.Y;
                if (p.Z < MinZ) MinZ = p.Z; if (p.Z > MaxZ) MaxZ = p.Z;
                Count++;
            }

            public Dictionary<string, object> ToDict()
            {
                if (!Valid)
                {
                    return new Dictionary<string, object>
                    {
                        ["min"] = new[] { 0f, 0f, 0f },
                        ["max"] = new[] { 0f, 0f, 0f },
                        ["size"] = new[] { 0f, 0f, 0f },
                        ["center"] = new[] { 0f, 0f, 0f }
                    };
                }
                return new Dictionary<string, object>
                {
                    ["min"] = new[] { MinX, MinY, MinZ },
                    ["max"] = new[] { MaxX, MaxY, MaxZ },
                    ["size"] = new[] { MaxX - MinX, MaxY - MinY, MaxZ - MinZ },
                    ["center"] = new[] { (MinX + MaxX) * 0.5f, (MinY + MaxY) * 0.5f, (MinZ + MaxZ) * 0.5f }
                };
            }
        }

        private sealed class AssetEntry
        {
            public string Path;
            public string ResolvedPath;
            public string Kind;
            public bool Exists;
            public bool IsBuiltinToon;
            public long? SizeBytes;
            public List<Dictionary<string, object>> UsedBy;
        }

        private static string BuildBoneFlagString(IPXBone b)
        {
            var sb = new StringBuilder();
            Action<string> add = f => { if (sb.Length > 0) sb.Append(','); sb.Append(f); };
            if (b.IsRotation) add("R");
            if (b.IsTranslation) add("T");
            if (b.Visible) add("V");
            if (b.Controllable) add("C");
            if (b.IsIK) add("IK");
            if (b.IsAfterPhysics) add("AP");
            if (b.IsAppendRotation) add("AR");
            if (b.IsAppendTranslation) add("AT");
            if (b.IsFixAxis) add("FA");
            if (b.IsLocalFrame) add("LF");
            return sb.ToString();
        }

        private static int? ParsePanelFilter(object raw)
        {
            if (raw == null) return null;
            if (JsonCodec.TryToInt(raw, out int idx)) return idx;
            string s = raw.ToString().Trim().ToLowerInvariant();
            switch (s)
            {
                case "system": case "sys": return 0;
                case "eyebrow": case "brow": return 1;
                case "eye": return 2;
                case "lip": case "mouth": return 3;
                case "other": return 4;
                default: return null;
            }
        }

        private static string GetWeightType(IPXVertex v)
        {
            if (v.SDEF) return "SDEF";
            if (v.QDEF) return "QDEF";
            if (v.Bone3 != null || v.Bone4 != null) return "BDEF4";
            if (v.Bone2 != null) return "BDEF2";
            return "BDEF1";
        }

        private static float GetWeightSum(IPXVertex v)
        {
            float sum = 0f;
            if (v.Bone1 != null) sum += v.Weight1;
            if (v.Bone2 != null) sum += v.Weight2;
            if (v.Bone3 != null) sum += v.Weight3;
            if (v.Bone4 != null) sum += v.Weight4;
            return sum;
        }

        private static void IncludeBoneWeight(AabbAcc[] accs, int[] counts, PmxIndexMap map, IPXBone b, float w, float minWeight, V3 pos)
        {
            if (b == null || w < minWeight) return;
            int bi = map.IndexOf(b);
            if (bi < 0 || bi >= accs.Length) return;
            if (accs[bi] == null) accs[bi] = new AabbAcc();
            accs[bi].Include(pos);
            counts[bi]++;
        }

        private static void AccumBoneWeight(PmxIndexMap map, IPXBone b, float w, float minWeight, HashSet<int> seen, Dictionary<int, int> counts, Dictionary<int, double> sums)
        {
            if (b == null || w < minWeight) return;
            int bi = map.IndexOf(b);
            if (bi < 0) return;
            if (seen.Add(bi))
                counts[bi] = counts.ContainsKey(bi) ? counts[bi] + 1 : 1;
            sums[bi] = sums.ContainsKey(bi) ? sums[bi] + w : w;
        }

        private static void TagVertMat(List<int>[] vertMats, int vi, int mi)
        {
            if (vi < 0 || vi >= vertMats.Length) return;
            var list = vertMats[vi];
            if (list == null)
            {
                list = new List<int>(2);
                vertMats[vi] = list;
            }
            if (!list.Contains(mi)) list.Add(mi);
        }

        private static HashSet<int> CollectSubtreeBones(IPXPmx pmx, PmxIndexMap map, int rootIdx)
        {
            int n = pmx.Bone.Count;
            var children = new List<int>[n];
            for (int i = 0; i < n; i++) children[i] = new List<int>();
            for (int i = 0; i < n; i++)
            {
                int pi = map.IndexOf(pmx.Bone[i].Parent);
                if (pi >= 0 && pi != i) children[pi].Add(i);
            }

            var set = new HashSet<int>();
            var q = new Queue<int>();
            set.Add(rootIdx);
            q.Enqueue(rootIdx);
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                foreach (int ch in children[cur])
                {
                    if (set.Add(ch)) q.Enqueue(ch);
                }
            }
            return set;
        }

        private static void CollectMorphTargetsRecursive(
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
                    int vi = map.IndexOf(vmo.Vertex); if (vi >= 0) verts.Add(vi);
                }
                else if (off is IPXUVMorphOffset uvmo)
                {
                    int vi = map.IndexOf(uvmo.Vertex); if (vi >= 0) verts.Add(vi);
                }
                else if (off is IPXBoneMorphOffset bmo)
                {
                    int bi = map.IndexOf(bmo.Bone); if (bi >= 0) bones.Add(bi);
                }
                else if (off is IPXMaterialMorphOffset mmo)
                {
                    int mi = map.IndexOf(mmo.Material); if (mi >= 0) mats.Add(mi);
                }
                else if (off is IPXImpulseMorphOffset imo)
                {
                    int rbi = map.IndexOf(imo.Body); if (rbi >= 0) bodies.Add(rbi);
                }
                else if (off is IPXGroupMorphOffset gmo && gmo.Morph != null)
                {
                    CollectMorphTargetsRecursive(gmo.Morph, map, verts, bones, mats, bodies, visited);
                }
            }
        }

        private static bool IsBadV3(V3 v)
        {
            if (v == null) return true;
            return float.IsNaN(v.X) || float.IsInfinity(v.X) ||
                   float.IsNaN(v.Y) || float.IsInfinity(v.Y) ||
                   float.IsNaN(v.Z) || float.IsInfinity(v.Z);
        }

        private static int[] TakeSamples(List<int> list, int maxSamples)
        {
            int take = Math.Min(maxSamples, list.Count);
            var arr = new int[take];
            for (int i = 0; i < take; i++) arr[i] = list[i];
            return arr;
        }

        private static int SeverityRank(string s)
        {
            if (s == "error") return 0;
            if (s == "warning") return 1;
            return 2;
        }

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= maxLen) return s ?? "";
            return s.Substring(0, maxLen) + "...";
        }
    }
}
