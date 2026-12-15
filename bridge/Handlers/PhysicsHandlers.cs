using System;
using System.Collections.Generic;
using PEPlugin.Pmd;
using PEPlugin.Pmx;
using PEPlugin.SDX;
using PEPlugin.View;
using PmxAgentBridge.Core;
using PmxAgentBridge.Server;

namespace PmxAgentBridge.Handlers
{
    public sealed class PhysicsHandlers : IOperationHandler
    {
        private const float Deg2Rad = (float)(Math.PI / 180.0);
        private const float Rad2Deg = (float)(180.0 / Math.PI);

        public string[] Domains => new[] { "body", "joint", "softbody" };

        public object Handle(string domain, string action, BridgeContext ctx, JsonArgs args)
        {
            switch (domain)
            {
                case "body":
                    return HandleBody(action, ctx, args);
                case "joint":
                    return HandleJoint(action, ctx, args);
                case "softbody":
                    return HandleSoftBody(action, ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_DOMAIN", "PhysicsHandlers does not handle domain '" + domain + "'.");
            }
        }

        // =====================================================================
        // DOMAIN: body
        // =====================================================================

        private object HandleBody(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "list": return BodyList(ctx, args);
                case "get": return BodyGet(ctx, args);
                case "create": return BodyCreate(ctx, args);
                case "update": return BodyUpdate(ctx, args);
                case "delete": return BodyDelete(ctx, args);
                case "reorder": return BodyReorder(ctx, args);
                case "set_group_batch": return BodySetGroupBatch(ctx, args);
                case "set_visibility": return BodySetVisibility(ctx, args);
                case "align_to_bone": return BodyAlignToBone(ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'body." + action + "'.");
            }
        }

        private object BodyList(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            string detail = ctx.Fold.Detail;

            BodyMode? modeFilter = args.Has("mode") ? (BodyMode?)ParseBodyMode(args.GetRaw("mode")) : null;
            int? groupFilter = args.GetNullableInt("group");
            BodyBoxKind? boxFilter = args.Has("boxKind") ? (BodyBoxKind?)ParseBoxKind(args.GetRaw("boxKind")) : null;
            IPXBone boneFilter = args.Has("bone") ? map.ResolveBoneObj(args.GetRaw("bone")) : null;
            string filter = args.GetString("filter", null);

            if (!modeFilter.HasValue && !groupFilter.HasValue && !boxFilter.HasValue && boneFilter == null && string.IsNullOrEmpty(filter))
            {
                return ResponseShaper.Paginate(
                    pmx.Body,
                    ctx.Fold,
                    (rb, idx) => SerializeBody(rb, idx, map, detail),
                    "body");
            }

            var filtered = new List<KeyValuePair<int, IPXBody>>();
            for (int i = 0; i < pmx.Body.Count; i++)
            {
                var rb = pmx.Body[i];
                if (modeFilter.HasValue && rb.Mode != modeFilter.Value) continue;
                if (groupFilter.HasValue && rb.Group != groupFilter.Value) continue;
                if (boxFilter.HasValue && rb.BoxKind != boxFilter.Value) continue;
                if (boneFilter != null && !ReferenceEquals(rb.Bone, boneFilter)) continue;
                if (!string.IsNullOrEmpty(filter))
                {
                    bool match = (rb.Name != null && rb.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                 (rb.NameE != null && rb.NameE.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!match) continue;
                }
                filtered.Add(new KeyValuePair<int, IPXBody>(i, rb));
            }

            return ResponseShaper.PaginateIndexed(
                filtered,
                ctx.Fold,
                (rb, idx) => SerializeBody(rb, idx, map, detail),
                "body");
        }

        private object BodyGet(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveBodyArg(map, args);
            string detail = args.Has("detail") ? ctx.Fold.Detail : "full";
            var row = SerializeBody(pmx.Body[idx], idx, map, detail);
            if (ctx.Fold.Fields != null && ctx.Fold.Fields.Length > 0)
                row = ResponseShaper.Project(row, ctx.Fold.Fields);
            return row;
        }

        private object BodyCreate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var rb = ctx.Builder.Body();

            rb.Name = args.RequireString("name");
            rb.NameE = args.GetString("nameE", "") ?? "";
            rb.Group = 0;
            rb.BoxKind = BodyBoxKind.Sphere;
            rb.BoxSize = new V3(0.5f, 0.5f, 0.5f);
            rb.Position = new V3(0f, 0f, 0f);
            rb.Rotation = new V3(0f, 0f, 0f);
            rb.Mass = 1.0f;
            rb.PositionDamping = 0.5f;
            rb.RotationDamping = 0.5f;
            rb.Restitution = 0.0f;
            rb.Friction = 0.5f;
            rb.Mode = BodyMode.Static;

            ApplyBodyProps(rb, map, args);

            // If position was not explicitly supplied and a bone was attached, place body at bone position
            if (!args.Has("position") && rb.Bone != null && rb.Bone.Position != null)
            {
                rb.Position = new V3(rb.Bone.Position.X, rb.Bone.Position.Y, rb.Bone.Position.Z);
            }

            int idx;
            int? insertAt = args.GetNullableInt("insertAt");
            if (insertAt.HasValue && insertAt.Value >= 0 && insertAt.Value <= pmx.Body.Count)
            {
                pmx.Body.Insert(insertAt.Value, rb);
                idx = insertAt.Value;
            }
            else
            {
                pmx.Body.Add(rb);
                idx = pmx.Body.Count - 1;
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Body, ModelRefreshKind.All);

            var afterMap = PmxIndexMap.Build(pmx);
            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["body"] = SerializeBody(rb, idx, afterMap, "standard"),
                ["totalBodies"] = pmx.Body.Count
            };
        }

        private object BodyUpdate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveBodyArg(map, args);
            var rb = pmx.Body[idx];

            ApplyBodyProps(rb, map, args);

            ctx.CommitPmx(pmx, PmxUpdateObject.Body, new[] { idx }, UpdateObject.Body, ModelRefreshKind.Body);

            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["body"] = SerializeBody(rb, idx, map, "standard")
            };
        }

        private object BodyDelete(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var targetIndices = ResolveBodyIndicesArg(map, args);
            if (targetIndices.Length == 0)
                throw new BridgeException("INVALID_PARAMS", "Provide 'body' or 'bodies' to delete.");

            bool deleteConnectedJoints = args.GetBool("deleteConnectedJoints", false);
            var toDelete = new HashSet<IPXBody>(ReferenceEqualityComparer<IPXBody>.Instance);
            for (int i = 0; i < targetIndices.Length; i++)
                toDelete.Add(pmx.Body[targetIndices[i]]);

            // Clean up referencing joints
            int removedJoints = 0;
            int clearedJointRefs = 0;
            for (int ji = pmx.Joint.Count - 1; ji >= 0; ji--)
            {
                var j = pmx.Joint[ji];
                bool hitA = j.BodyA != null && toDelete.Contains(j.BodyA);
                bool hitB = j.BodyB != null && toDelete.Contains(j.BodyB);
                if (!hitA && !hitB) continue;

                if (deleteConnectedJoints)
                {
                    pmx.Joint.RemoveAt(ji);
                    removedJoints++;
                }
                else
                {
                    if (hitA) { j.BodyA = null; clearedJointRefs++; }
                    if (hitB) { j.BodyB = null; clearedJointRefs++; }
                }
            }

            // Clean up impulse morph offsets
            int removedImpulseOffsets = 0;
            for (int mi = 0; mi < pmx.Morph.Count; mi++)
            {
                var m = pmx.Morph[mi];
                if (!m.IsImpulse) continue;
                for (int oi = m.Offsets.Count - 1; oi >= 0; oi--)
                {
                    var io = m.Offsets[oi] as IPXImpulseMorphOffset;
                    if (io != null && io.Body != null && toDelete.Contains(io.Body))
                    {
                        m.Offsets.RemoveAt(oi);
                        removedImpulseOffsets++;
                    }
                }
            }

            // Clean up softbody anchors
            int removedAnchors = 0;
            for (int si = 0; si < pmx.SoftBody.Count; si++)
            {
                var sb = pmx.SoftBody[si];
                for (int ai = sb.Anchors.Count - 1; ai >= 0; ai--)
                {
                    var a = sb.Anchors[ai];
                    if (a != null && a.Body != null && toDelete.Contains(a.Body))
                    {
                        sb.Anchors.RemoveAt(ai);
                        removedAnchors++;
                    }
                }
            }

            for (int bi = pmx.Body.Count - 1; bi >= 0; bi--)
            {
                if (toDelete.Contains(pmx.Body[bi]))
                    pmx.Body.RemoveAt(bi);
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["deletedBodies"] = toDelete.Count,
                ["removedJoints"] = removedJoints,
                ["clearedJointRefs"] = clearedJointRefs,
                ["removedImpulseOffsets"] = removedImpulseOffsets,
                ["removedSoftBodyAnchors"] = removedAnchors,
                ["remainingBodies"] = pmx.Body.Count
            };
        }

        private object BodyReorder(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);

            if (args.Has("order"))
            {
                MeshHandlers.ReorderListByPermutation(pmx.Body, args.GetIntArray("order"), "body");
            }
            else
            {
                int fromIdx = args.Has("from")
                    ? map.ResolveBody(args.GetRaw("from"))
                    : ResolveBodyArg(map, args);
                int toIdx = args.Has("toIndex")
                    ? args.RequireInt("toIndex")
                    : (args.Has("to") ? args.RequireInt("to") : args.RequireInt("targetIndex"));
                MeshHandlers.MoveListItem(pmx.Body, fromIdx, toIdx, "body");
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Body, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["reordered"] = true,
                ["totalBodies"] = pmx.Body.Count
            };
        }

        private object BodySetGroupBatch(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var indices = ResolveBodyIndicesArg(map, args);
            if (indices.Length == 0)
                throw new BridgeException("INVALID_PARAMS", "Provide 'bodies' (array of indices or names).");

            int? group = args.GetNullableInt("group");
            if (group.HasValue && (group.Value < 0 || group.Value > 15))
                throw new BridgeException("INVALID_PARAMS", "Collision group must be in range 0..15.");

            bool hasPass = args.Has("passGroups") || args.Has("passGroup");
            bool[] passMask = hasPass ? ParsePassGroupMask(args.Has("passGroups") ? args.GetRaw("passGroups") : args.GetRaw("passGroup")) : null;
            int[] addPass = args.GetIntArray("addPassGroups");
            int[] removePass = args.GetIntArray("removePassGroups");

            for (int i = 0; i < indices.Length; i++)
            {
                var rb = pmx.Body[indices[i]];
                if (group.HasValue) rb.Group = group.Value;
                if (passMask != null && rb.PassGroup != null)
                {
                    for (int g = 0; g < 16 && g < rb.PassGroup.Length; g++)
                        rb.PassGroup[g] = passMask[g];
                }
                if (addPass != null && rb.PassGroup != null)
                {
                    for (int k = 0; k < addPass.Length; k++)
                    {
                        if (addPass[k] >= 0 && addPass[k] < rb.PassGroup.Length)
                            rb.PassGroup[addPass[k]] = true;
                    }
                }
                if (removePass != null && rb.PassGroup != null)
                {
                    for (int k = 0; k < removePass.Length; k++)
                    {
                        if (removePass[k] >= 0 && removePass[k] < rb.PassGroup.Length)
                            rb.PassGroup[removePass[k]] = false;
                    }
                }
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.Body, indices, UpdateObject.Body, ModelRefreshKind.Body);

            return new Dictionary<string, object>
            {
                ["updated"] = indices.Length,
                ["indices"] = indices
            };
        }

        private object BodySetVisibility(BridgeContext ctx, JsonArgs args)
        {
            bool visible = args.GetBool("visible", true);
            bool hasSubset = args.Has("bodies") || args.Has("indices") || args.Has("body");

            if (hasSubset)
            {
                var pmx = ctx.GetWorkingPmx();
                var map = PmxIndexMap.Build(pmx);
                var indices = ResolveBodyIndicesArg(map, args);

                bool perBodyApplied = ctx.RunOnUi(() =>
                {
                    var visIfc = ctx.Connector.View.PmxView as IPXBodyJointVisibleChange;
                    if (visIfc == null) return false;
                    var arr = visIfc.GetBodyVisibles();
                    if (arr == null || arr.Length < pmx.Body.Count)
                    {
                        arr = new bool[pmx.Body.Count];
                        for (int i = 0; i < arr.Length; i++) arr[i] = true;
                    }
                    for (int i = 0; i < indices.Length; i++)
                    {
                        if (indices[i] >= 0 && indices[i] < arr.Length)
                            arr[indices[i]] = visible;
                    }
                    visIfc.SetBodyVisibles(arr);
                    ctx.Connector.View.PmxView.UpdateView();
                    return true;
                });

                return new Dictionary<string, object>
                {
                    ["visible"] = visible,
                    ["updated"] = indices.Length,
                    ["indices"] = indices,
                    ["perBodyApplied"] = perBodyApplied
                };
            }

            ctx.RunOnUi(() =>
            {
                ctx.Connector.View.PmxViewSetting.Visible_Body = visible;
                ctx.Connector.View.PmxView.UpdateView();
            });

            return new Dictionary<string, object>
            {
                ["visible"] = visible,
                ["scope"] = "global"
            };
        }

        private object BodyAlignToBone(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveBodyArg(map, args);
            var rb = pmx.Body[idx];

            if (rb.Bone == null)
                throw new BridgeException("INVALID_STATE", "Rigid body '" + rb.Name + "' is not attached to any bone.");

            var bone = rb.Bone;
            var offset = args.GetV3("offset", new V3(0f, 0f, 0f));
            bool alignRotation = args.GetBool("alignRotation", false);
            bool useMidpoint = args.GetBool("useMidpoint", false);

            var bp = bone.Position ?? new V3(0f, 0f, 0f);
            V3 tailDir = null;
            if (bone.ToBone != null && bone.ToBone.Position != null)
            {
                tailDir = new V3(
                    bone.ToBone.Position.X - bp.X,
                    bone.ToBone.Position.Y - bp.Y,
                    bone.ToBone.Position.Z - bp.Z);
            }
            else if (bone.ToOffset != null && bone.ToOffset.LengthSq() > 1e-8f)
            {
                tailDir = new V3(bone.ToOffset.X, bone.ToOffset.Y, bone.ToOffset.Z);
            }

            if (useMidpoint && tailDir != null)
            {
                rb.Position = new V3(
                    bp.X + tailDir.X * 0.5f + offset.X,
                    bp.Y + tailDir.Y * 0.5f + offset.Y,
                    bp.Z + tailDir.Z * 0.5f + offset.Z);
            }
            else
            {
                rb.Position = new V3(bp.X + offset.X, bp.Y + offset.Y, bp.Z + offset.Z);
            }

            if (alignRotation && tailDir != null)
            {
                float len = tailDir.Length();
                if (len > 1e-5f)
                {
                    // Align local +Y axis of capsule/box to bone direction (left-handed Y-up)
                    double dx = tailDir.X / len;
                    double dy = tailDir.Y / len;
                    double dz = tailDir.Z / len;
                    double horiz = Math.Sqrt(dx * dx + dz * dz);
                    // Pitch around X from +Y toward +Z, Yaw around Y
                    float rx = (float)Math.Atan2(horiz, dy);
                    float ry = (horiz > 1e-6) ? (float)Math.Atan2(dx, dz) : 0f;
                    rb.Rotation = new V3(rx, ry, 0f);
                }
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.Body, new[] { idx }, UpdateObject.Body, ModelRefreshKind.Body);

            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["body"] = SerializeBody(rb, idx, map, "standard")
            };
        }

        // =====================================================================
        // DOMAIN: joint
        // =====================================================================

        private object HandleJoint(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "list": return JointList(ctx, args);
                case "get": return JointGet(ctx, args);
                case "create": return JointCreate(ctx, args);
                case "update": return JointUpdate(ctx, args);
                case "delete": return JointDelete(ctx, args);
                case "reorder": return JointReorder(ctx, args);
                case "set_visibility": return JointSetVisibility(ctx, args);
                case "reset_limits": return JointResetLimits(ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'joint." + action + "'.");
            }
        }

        private object JointList(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            string detail = ctx.Fold.Detail;

            JointKind? kindFilter = args.Has("kind") ? (JointKind?)ParseJointKind(args.GetRaw("kind")) : null;
            IPXBody bodyFilter = args.Has("body") ? map.ResolveBodyObj(args.GetRaw("body")) : null;
            string filter = args.GetString("filter", null);

            if (!kindFilter.HasValue && bodyFilter == null && string.IsNullOrEmpty(filter))
            {
                return ResponseShaper.Paginate(
                    pmx.Joint,
                    ctx.Fold,
                    (j, idx) => SerializeJoint(j, idx, map, detail),
                    "joint");
            }

            var filtered = new List<KeyValuePair<int, IPXJoint>>();
            for (int i = 0; i < pmx.Joint.Count; i++)
            {
                var j = pmx.Joint[i];
                if (kindFilter.HasValue && j.Kind != kindFilter.Value) continue;
                if (bodyFilter != null && !ReferenceEquals(j.BodyA, bodyFilter) && !ReferenceEquals(j.BodyB, bodyFilter)) continue;
                if (!string.IsNullOrEmpty(filter))
                {
                    bool match = (j.Name != null && j.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                 (j.NameE != null && j.NameE.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!match) continue;
                }
                filtered.Add(new KeyValuePair<int, IPXJoint>(i, j));
            }

            return ResponseShaper.PaginateIndexed(
                filtered,
                ctx.Fold,
                (j, idx) => SerializeJoint(j, idx, map, detail),
                "joint");
        }

        private object JointGet(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveJointArg(map, args);
            string detail = args.Has("detail") ? ctx.Fold.Detail : "full";
            var row = SerializeJoint(pmx.Joint[idx], idx, map, detail);
            if (ctx.Fold.Fields != null && ctx.Fold.Fields.Length > 0)
                row = ResponseShaper.Project(row, ctx.Fold.Fields);
            return row;
        }

        private object JointCreate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var j = ctx.Builder.Joint();

            j.Name = args.RequireString("name");
            j.NameE = args.GetString("nameE", "") ?? "";
            j.Kind = JointKind.Sp6DOF;
            j.Position = new V3(0f, 0f, 0f);
            j.Rotation = new V3(0f, 0f, 0f);
            j.Limit_MoveLow = new V3(0f, 0f, 0f);
            j.Limit_MoveHigh = new V3(0f, 0f, 0f);
            j.Limit_AngleLow = new V3(-15f * Deg2Rad, -15f * Deg2Rad, -15f * Deg2Rad);
            j.Limit_AngleHigh = new V3(15f * Deg2Rad, 15f * Deg2Rad, 15f * Deg2Rad);
            j.SpringConst_Move = new V3(0f, 0f, 0f);
            j.SpringConst_Rotate = new V3(0f, 0f, 0f);

            ApplyJointProps(j, map, args);

            if (!args.Has("position") && j.BodyB != null && j.BodyB.Position != null)
            {
                j.Position = new V3(j.BodyB.Position.X, j.BodyB.Position.Y, j.BodyB.Position.Z);
            }

            int idx;
            int? insertAt = args.GetNullableInt("insertAt");
            if (insertAt.HasValue && insertAt.Value >= 0 && insertAt.Value <= pmx.Joint.Count)
            {
                pmx.Joint.Insert(insertAt.Value, j);
                idx = insertAt.Value;
            }
            else
            {
                pmx.Joint.Add(j);
                idx = pmx.Joint.Count - 1;
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Joint, ModelRefreshKind.All);

            var afterMap = PmxIndexMap.Build(pmx);
            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["joint"] = SerializeJoint(j, idx, afterMap, "standard"),
                ["totalJoints"] = pmx.Joint.Count
            };
        }

        private object JointUpdate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveJointArg(map, args);
            var j = pmx.Joint[idx];

            ApplyJointProps(j, map, args);

            ctx.CommitPmx(pmx, PmxUpdateObject.Joint, new[] { idx }, UpdateObject.Joint, ModelRefreshKind.Joint);

            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["joint"] = SerializeJoint(j, idx, map, "standard")
            };
        }

        private object JointDelete(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var targetIndices = ResolveJointIndicesArg(map, args, allowAllFallback: false);

            var sorted = new List<int>(targetIndices);
            sorted.Sort();
            for (int i = sorted.Count - 1; i >= 0; i--)
                pmx.Joint.RemoveAt(sorted[i]);

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Joint, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["deletedJoints"] = sorted.Count,
                ["remainingJoints"] = pmx.Joint.Count
            };
        }

        private object JointReorder(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);

            if (args.Has("order"))
            {
                MeshHandlers.ReorderListByPermutation(pmx.Joint, args.GetIntArray("order"), "joint");
            }
            else
            {
                int fromIdx = args.Has("from")
                    ? map.ResolveJoint(args.GetRaw("from"))
                    : ResolveJointArg(map, args);
                int toIdx = args.Has("toIndex")
                    ? args.RequireInt("toIndex")
                    : (args.Has("to") ? args.RequireInt("to") : args.RequireInt("targetIndex"));
                MeshHandlers.MoveListItem(pmx.Joint, fromIdx, toIdx, "joint");
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.Joint, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["reordered"] = true,
                ["totalJoints"] = pmx.Joint.Count
            };
        }

        private object JointSetVisibility(BridgeContext ctx, JsonArgs args)
        {
            bool visible = args.GetBool("visible", true);
            bool hasSubset = args.Has("joints") || args.Has("indices") || args.Has("joint");

            if (hasSubset)
            {
                var pmx = ctx.GetWorkingPmx();
                var map = PmxIndexMap.Build(pmx);
                var indices = ResolveJointIndicesArg(map, args, allowAllFallback: false);

                bool perJointApplied = ctx.RunOnUi(() =>
                {
                    var visIfc = ctx.Connector.View.PmxView as IPXBodyJointVisibleChange;
                    if (visIfc == null) return false;
                    var arr = visIfc.GetJointVisibles();
                    if (arr == null || arr.Length < pmx.Joint.Count)
                    {
                        arr = new bool[pmx.Joint.Count];
                        for (int i = 0; i < arr.Length; i++) arr[i] = true;
                    }
                    for (int i = 0; i < indices.Length; i++)
                    {
                        if (indices[i] >= 0 && indices[i] < arr.Length)
                            arr[indices[i]] = visible;
                    }
                    visIfc.SetJointVisibles(arr);
                    ctx.Connector.View.PmxView.UpdateView();
                    return true;
                });

                return new Dictionary<string, object>
                {
                    ["visible"] = visible,
                    ["updated"] = indices.Length,
                    ["indices"] = indices,
                    ["perJointApplied"] = perJointApplied
                };
            }

            ctx.RunOnUi(() =>
            {
                ctx.Connector.View.PmxViewSetting.Visible_Joint = visible;
                ctx.Connector.View.PmxView.UpdateView();
            });

            return new Dictionary<string, object>
            {
                ["visible"] = visible,
                ["scope"] = "global"
            };
        }

        private object JointResetLimits(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var indices = ResolveJointIndicesArg(map, args, allowAllFallback: true);

            float angleDeg = args.GetFloat("angleRangeDeg", 0f);
            float angleRad = Math.Abs(angleDeg) * Deg2Rad;
            float moveRange = Math.Abs(args.GetFloat("moveRange", 0f));
            bool resetSprings = args.GetBool("resetSprings", true);

            for (int i = 0; i < indices.Length; i++)
            {
                var j = pmx.Joint[indices[i]];
                j.Limit_MoveLow = new V3(-moveRange, -moveRange, -moveRange);
                j.Limit_MoveHigh = new V3(moveRange, moveRange, moveRange);
                j.Limit_AngleLow = new V3(-angleRad, -angleRad, -angleRad);
                j.Limit_AngleHigh = new V3(angleRad, angleRad, angleRad);
                if (resetSprings)
                {
                    j.SpringConst_Move = new V3(0f, 0f, 0f);
                    j.SpringConst_Rotate = new V3(0f, 0f, 0f);
                }
            }

            if (indices.Length > 0)
                ctx.CommitPmx(pmx, PmxUpdateObject.Joint, indices, UpdateObject.Joint, ModelRefreshKind.Joint);

            return new Dictionary<string, object>
            {
                ["updated"] = indices.Length,
                ["angleRangeDeg"] = angleDeg,
                ["moveRange"] = moveRange,
                ["resetSprings"] = resetSprings
            };
        }

        // =====================================================================
        // DOMAIN: softbody
        // =====================================================================

        private object HandleSoftBody(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "list": return SoftBodyList(ctx, args);
                case "get": return SoftBodyGet(ctx, args);
                case "create": return SoftBodyCreate(ctx, args);
                case "update": return SoftBodyUpdate(ctx, args);
                case "delete": return SoftBodyDelete(ctx, args);
                case "set_anchors": return SoftBodySetAnchors(ctx, args);
                case "set_pins": return SoftBodySetPins(ctx, args);
                case "clear_anchors_pins": return SoftBodyClearAnchorsPins(ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'softbody." + action + "'.");
            }
        }

        private object SoftBodyList(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            string detail = ctx.Fold.Detail;

            return ResponseShaper.Paginate(
                pmx.SoftBody,
                ctx.Fold,
                (sb, idx) => SerializeSoftBody(sb, idx, map, detail),
                "softbody");
        }

        private object SoftBodyGet(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveSoftBodyArg(map, args);
            string detail = args.Has("detail") ? ctx.Fold.Detail : "full";
            var row = SerializeSoftBody(pmx.SoftBody[idx], idx, map, detail);
            if (ctx.Fold.Fields != null && ctx.Fold.Fields.Length > 0)
                row = ResponseShaper.Project(row, ctx.Fold.Fields);
            return row;
        }

        private object SoftBodyCreate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var sb = ctx.Builder.SoftBody();

            sb.Name = args.RequireString("name");
            sb.NameE = args.GetString("nameE", "") ?? "";
            sb.Shape = SoftBodyShape.TriMesh;
            sb.Group = 0;
            sb.TotalMass = 1.0f;
            sb.Margin = 0.05f;

            ApplySoftBodyProps(sb, map, args);

            // SoftBody is a PMX 2.1 feature; upgrade header version if currently 2.0
            if (pmx.Header.Version < 2.1f)
                pmx.Header.Version = 2.1f;

            int idx;
            int? insertAt = args.GetNullableInt("insertAt");
            if (insertAt.HasValue && insertAt.Value >= 0 && insertAt.Value <= pmx.SoftBody.Count)
            {
                pmx.SoftBody.Insert(insertAt.Value, sb);
                idx = insertAt.Value;
            }
            else
            {
                pmx.SoftBody.Add(sb);
                idx = pmx.SoftBody.Count - 1;
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            var afterMap = PmxIndexMap.Build(pmx);
            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["softbody"] = SerializeSoftBody(sb, idx, afterMap, "standard"),
                ["totalSoftBodies"] = pmx.SoftBody.Count
            };
        }

        private object SoftBodyUpdate(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveSoftBodyArg(map, args);
            var sb = pmx.SoftBody[idx];

            ApplySoftBodyProps(sb, map, args);

            ctx.CommitPmx(pmx, PmxUpdateObject.SoftBody, new[] { idx }, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["index"] = idx,
                ["softbody"] = SerializeSoftBody(sb, idx, map, "standard")
            };
        }

        private object SoftBodyDelete(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            var targetIndices = ResolveSoftBodyIndicesArg(map, args);
            if (targetIndices.Length == 0)
                throw new BridgeException("INVALID_PARAMS", "Provide 'softbody' or 'softbodies' to delete.");

            var sorted = new List<int>(targetIndices);
            sorted.Sort();
            for (int i = sorted.Count - 1; i >= 0; i--)
                pmx.SoftBody.RemoveAt(sorted[i]);

            ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["deletedSoftBodies"] = sorted.Count,
                ["remainingSoftBodies"] = pmx.SoftBody.Count
            };
        }

        private object SoftBodySetAnchors(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveSoftBodyArg(map, args);
            var sb = pmx.SoftBody[idx];

            var list = args.GetArgsList("anchors");
            if (list == null)
                throw new BridgeException("INVALID_PARAMS", "Parameter 'anchors' must be an array of { body, vertex, isNear? }.");

            string mode = (args.GetString("mode", "replace") ?? "replace").Trim().ToLowerInvariant();
            if (mode == "replace")
                sb.Anchors.Clear();

            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                var body = map.ResolveBodyObj(item.GetRaw("body"));
                int vi = item.RequireInt("vertex");
                MeshHandlers.ValidateRange(vi, pmx.Vertex.Count, "vertex");
                bool isNear = item.Has("isNear") ? item.GetBool("isNear", false) : item.GetBool("near", false);

                var anchor = ctx.Builder.SoftBodyAnchor();
                anchor.Body = body;
                anchor.Vertex = pmx.Vertex[vi];
                anchor.Near = isNear;
                sb.Anchors.Add(anchor);
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.SoftBody, new[] { idx }, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["softbodyIndex"] = idx,
                ["mode"] = mode,
                ["anchorCount"] = sb.Anchors.Count
            };
        }

        private object SoftBodySetPins(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveSoftBodyArg(map, args);
            var sb = pmx.SoftBody[idx];

            var verts = args.GetIntArray("vertices");
            if (verts == null)
                throw new BridgeException("INVALID_PARAMS", "Parameter 'vertices' must be an array of vertex indices.");

            string mode = (args.GetString("mode", "replace") ?? "replace").Trim().ToLowerInvariant();
            var seen = new HashSet<IPXVertex>(ReferenceEqualityComparer<IPXVertex>.Instance);
            if (mode == "replace")
            {
                sb.Pins.Clear();
            }
            else
            {
                for (int i = 0; i < sb.Pins.Count; i++)
                {
                    if (sb.Pins[i] != null) seen.Add(sb.Pins[i]);
                }
            }

            int added = 0;
            for (int i = 0; i < verts.Length; i++)
            {
                int vi = verts[i];
                MeshHandlers.ValidateRange(vi, pmx.Vertex.Count, "vertex");
                var v = pmx.Vertex[vi];
                if (seen.Add(v))
                {
                    sb.Pins.Add(v);
                    added++;
                }
            }

            ctx.CommitPmx(pmx, PmxUpdateObject.SoftBody, new[] { idx }, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["softbodyIndex"] = idx,
                ["mode"] = mode,
                ["added"] = added,
                ["pinCount"] = sb.Pins.Count
            };
        }

        private object SoftBodyClearAnchorsPins(BridgeContext ctx, JsonArgs args)
        {
            var pmx = ctx.GetWorkingPmx();
            var map = PmxIndexMap.Build(pmx);
            int idx = ResolveSoftBodyArg(map, args);
            var sb = pmx.SoftBody[idx];

            bool clearAnchors = args.GetBool("clearAnchors", true);
            bool clearPins = args.GetBool("clearPins", true);
            int clearedAnchors = 0;
            int clearedPins = 0;

            if (clearAnchors)
            {
                clearedAnchors = sb.Anchors.Count;
                sb.Anchors.Clear();
            }
            if (clearPins)
            {
                clearedPins = sb.Pins.Count;
                sb.Pins.Clear();
            }

            if (clearedAnchors > 0 || clearedPins > 0)
                ctx.CommitPmx(pmx, PmxUpdateObject.SoftBody, new[] { idx }, UpdateObject.All, ModelRefreshKind.All);

            return new Dictionary<string, object>
            {
                ["softbodyIndex"] = idx,
                ["clearedAnchors"] = clearedAnchors,
                ["clearedPins"] = clearedPins,
                ["remainingAnchors"] = sb.Anchors.Count,
                ["remainingPins"] = sb.Pins.Count
            };
        }

        // =====================================================================
        // Serialization & Property Helpers
        // =====================================================================

        private static Dictionary<string, object> SerializeBody(IPXBody rb, int idx, PmxIndexMap map, string detail)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = idx,
                ["name"] = rb.Name ?? "",
                ["nameE"] = rb.NameE ?? "",
                ["bone"] = map.IndexOf(rb.Bone),
                ["boneName"] = rb.Bone != null ? rb.Bone.Name : null,
                ["mode"] = rb.Mode.ToString(),
                ["group"] = rb.Group,
                ["boxKind"] = rb.BoxKind.ToString().ToLowerInvariant(),
                ["size"] = JsonCodec.V3ToArray(rb.BoxSize),
                ["position"] = JsonCodec.V3ToArray(rb.Position),
                ["mass"] = JsonCodec.SanitizeFloat(rb.Mass)
            };

            if (detail == "compact") return d;

            d["rotationRad"] = JsonCodec.V3ToArray(rb.Rotation);
            d["rotationDeg"] = V3RadToDegArray(rb.Rotation);
            d["linearDamping"] = JsonCodec.SanitizeFloat(rb.PositionDamping);
            d["angularDamping"] = JsonCodec.SanitizeFloat(rb.RotationDamping);
            d["restitution"] = JsonCodec.SanitizeFloat(rb.Restitution);
            d["friction"] = JsonCodec.SanitizeFloat(rb.Friction);
            d["passGroupIndices"] = PassGroupToIndices(rb.PassGroup);

            if (detail == "full")
            {
                d["passGroups"] = CloneBoolArray16(rb.PassGroup);
            }

            return d;
        }

        private static void ApplyBodyProps(IPXBody rb, PmxIndexMap map, JsonArgs args)
        {
            if (args.Has("name")) rb.Name = args.GetString("name", rb.Name);
            if (args.ContainsKey("nameE")) rb.NameE = args.GetString("nameE", "") ?? "";
            if (args.ContainsKey("bone")) rb.Bone = MeshHandlers.ResolveNullableBone(map, args.GetRaw("bone"));
            if (args.Has("group"))
            {
                int g = args.GetInt("group", rb.Group);
                if (g < 0 || g > 15) throw new BridgeException("INVALID_PARAMS", "Body group must be 0..15.");
                rb.Group = g;
            }
            if (args.Has("passGroups") || args.Has("passGroup"))
            {
                var mask = ParsePassGroupMask(args.Has("passGroups") ? args.GetRaw("passGroups") : args.GetRaw("passGroup"));
                if (rb.PassGroup != null)
                {
                    for (int i = 0; i < 16 && i < rb.PassGroup.Length; i++)
                        rb.PassGroup[i] = mask[i];
                }
            }
            if (args.Has("boxKind")) rb.BoxKind = ParseBoxKind(args.GetRaw("boxKind"));
            if (args.Has("size")) rb.BoxSize = args.GetV3("size", rb.BoxSize);
            else if (args.Has("boxSize")) rb.BoxSize = args.GetV3("boxSize", rb.BoxSize);
            if (args.Has("position")) rb.Position = args.GetV3("position", rb.Position);
            if (args.Has("rotationDeg"))
            {
                var deg = args.GetV3("rotationDeg", new V3(0, 0, 0));
                rb.Rotation = new V3(deg.X * Deg2Rad, deg.Y * Deg2Rad, deg.Z * Deg2Rad);
            }
            else if (args.Has("rotation"))
            {
                rb.Rotation = args.GetV3("rotation", rb.Rotation);
            }
            if (args.Has("mass")) rb.Mass = args.GetFloat("mass", rb.Mass);
            if (args.Has("linearDamping")) rb.PositionDamping = args.GetFloat("linearDamping", rb.PositionDamping);
            else if (args.Has("positionDamping")) rb.PositionDamping = args.GetFloat("positionDamping", rb.PositionDamping);
            if (args.Has("angularDamping")) rb.RotationDamping = args.GetFloat("angularDamping", rb.RotationDamping);
            else if (args.Has("rotationDamping")) rb.RotationDamping = args.GetFloat("rotationDamping", rb.RotationDamping);
            if (args.Has("restitution")) rb.Restitution = args.GetFloat("restitution", rb.Restitution);
            if (args.Has("friction")) rb.Friction = args.GetFloat("friction", rb.Friction);
            if (args.Has("mode")) rb.Mode = ParseBodyMode(args.GetRaw("mode"));
        }

        private static Dictionary<string, object> SerializeJoint(IPXJoint j, int idx, PmxIndexMap map, string detail)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = idx,
                ["name"] = j.Name ?? "",
                ["nameE"] = j.NameE ?? "",
                ["kind"] = j.Kind.ToString(),
                ["kindCode"] = (int)j.Kind,
                ["bodyA"] = map.IndexOf(j.BodyA),
                ["bodyAName"] = j.BodyA != null ? j.BodyA.Name : null,
                ["bodyB"] = map.IndexOf(j.BodyB),
                ["bodyBName"] = j.BodyB != null ? j.BodyB.Name : null,
                ["position"] = JsonCodec.V3ToArray(j.Position)
            };

            if (detail == "compact") return d;

            d["rotationRad"] = JsonCodec.V3ToArray(j.Rotation);
            d["rotationDeg"] = V3RadToDegArray(j.Rotation);
            d["limitMoveLow"] = JsonCodec.V3ToArray(j.Limit_MoveLow);
            d["limitMoveHigh"] = JsonCodec.V3ToArray(j.Limit_MoveHigh);
            d["limitAngleLowDeg"] = V3RadToDegArray(j.Limit_AngleLow);
            d["limitAngleHighDeg"] = V3RadToDegArray(j.Limit_AngleHigh);

            if (detail == "full")
            {
                d["limitAngleLowRad"] = JsonCodec.V3ToArray(j.Limit_AngleLow);
                d["limitAngleHighRad"] = JsonCodec.V3ToArray(j.Limit_AngleHigh);
                d["springMove"] = JsonCodec.V3ToArray(j.SpringConst_Move);
                d["springRotate"] = JsonCodec.V3ToArray(j.SpringConst_Rotate);
            }

            return d;
        }

        private static void ApplyJointProps(IPXJoint j, PmxIndexMap map, JsonArgs args)
        {
            if (args.Has("name")) j.Name = args.GetString("name", j.Name);
            if (args.ContainsKey("nameE")) j.NameE = args.GetString("nameE", "") ?? "";
            if (args.Has("kind")) j.Kind = ParseJointKind(args.GetRaw("kind"));
            if (args.ContainsKey("bodyA")) j.BodyA = ResolveNullableBody(map, args.GetRaw("bodyA"));
            if (args.ContainsKey("bodyB")) j.BodyB = ResolveNullableBody(map, args.GetRaw("bodyB"));
            if (args.Has("position")) j.Position = args.GetV3("position", j.Position);

            if (args.Has("rotationDeg"))
            {
                var deg = args.GetV3("rotationDeg", new V3(0, 0, 0));
                j.Rotation = new V3(deg.X * Deg2Rad, deg.Y * Deg2Rad, deg.Z * Deg2Rad);
            }
            else if (args.Has("rotation"))
            {
                j.Rotation = args.GetV3("rotation", j.Rotation);
            }

            if (args.Has("limitMoveLow")) j.Limit_MoveLow = args.GetV3("limitMoveLow", j.Limit_MoveLow);
            if (args.Has("limitMoveHigh")) j.Limit_MoveHigh = args.GetV3("limitMoveHigh", j.Limit_MoveHigh);

            if (args.Has("limitAngleLowDeg"))
            {
                var deg = args.GetV3("limitAngleLowDeg", new V3(0, 0, 0));
                j.Limit_AngleLow = new V3(deg.X * Deg2Rad, deg.Y * Deg2Rad, deg.Z * Deg2Rad);
            }
            else if (args.Has("limitAngleLow"))
            {
                j.Limit_AngleLow = args.GetV3("limitAngleLow", j.Limit_AngleLow);
            }

            if (args.Has("limitAngleHighDeg"))
            {
                var deg = args.GetV3("limitAngleHighDeg", new V3(0, 0, 0));
                j.Limit_AngleHigh = new V3(deg.X * Deg2Rad, deg.Y * Deg2Rad, deg.Z * Deg2Rad);
            }
            else if (args.Has("limitAngleHigh"))
            {
                j.Limit_AngleHigh = args.GetV3("limitAngleHigh", j.Limit_AngleHigh);
            }

            if (args.Has("springMove")) j.SpringConst_Move = args.GetV3("springMove", j.SpringConst_Move);
            else if (args.Has("springConstMove")) j.SpringConst_Move = args.GetV3("springConstMove", j.SpringConst_Move);

            if (args.Has("springRotate")) j.SpringConst_Rotate = args.GetV3("springRotate", j.SpringConst_Rotate);
            else if (args.Has("springConstRotate")) j.SpringConst_Rotate = args.GetV3("springConstRotate", j.SpringConst_Rotate);
        }

        private static Dictionary<string, object> SerializeSoftBody(IPXSoftBody sb, int idx, PmxIndexMap map, string detail)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = idx,
                ["name"] = sb.Name ?? "",
                ["nameE"] = sb.NameE ?? "",
                ["shape"] = sb.Shape.ToString(),
                ["material"] = map.IndexOf(sb.Material),
                ["materialName"] = sb.Material != null ? sb.Material.Name : null,
                ["group"] = sb.Group,
                ["totalMass"] = JsonCodec.SanitizeFloat(sb.TotalMass),
                ["anchorCount"] = sb.Anchors?.Count ?? 0,
                ["pinCount"] = sb.Pins?.Count ?? 0
            };

            if (detail == "compact") return d;

            d["margin"] = JsonCodec.SanitizeFloat(sb.Margin);
            d["aeroModel"] = sb.AeroModel;
            d["generateBendingLinks"] = sb.GenerateBendingLinks;
            d["bendingLinkDistance"] = sb.BendingLinkDistance;
            d["generateClusters"] = sb.GenerateClusters;
            d["clusterCount"] = sb.ClusterCount;
            d["randomizeConstraints"] = sb.RandomizeConstraints;
            d["passGroupIndices"] = PassGroupToIndices(sb.PassGroup);

            if (detail == "full")
            {
                d["passGroups"] = CloneBoolArray16(sb.PassGroup);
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

                var anchors = new List<object>(sb.Anchors?.Count ?? 0);
                if (sb.Anchors != null)
                {
                    for (int ai = 0; ai < sb.Anchors.Count; ai++)
                    {
                        var a = sb.Anchors[ai];
                        anchors.Add(new Dictionary<string, object>
                        {
                            ["index"] = ai,
                            ["body"] = map.IndexOf(a.Body),
                            ["bodyName"] = a.Body != null ? a.Body.Name : null,
                            ["vertex"] = map.IndexOf(a.Vertex),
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

        private static void ApplySoftBodyProps(IPXSoftBody sb, PmxIndexMap map, JsonArgs args)
        {
            if (args.Has("name")) sb.Name = args.GetString("name", sb.Name);
            if (args.ContainsKey("nameE")) sb.NameE = args.GetString("nameE", "") ?? "";
            if (args.Has("shape")) sb.Shape = ParseSoftBodyShape(args.GetRaw("shape"));
            if (args.ContainsKey("material"))
            {
                object mk = args.GetRaw("material");
                if (mk == null || (JsonCodec.TryToInt(mk, out int mi) && mi < 0))
                    sb.Material = null;
                else
                    sb.Material = map.ResolveMaterialObj(mk);
            }
            if (args.Has("group"))
            {
                int g = args.GetInt("group", sb.Group);
                if (g < 0 || g > 15) throw new BridgeException("INVALID_PARAMS", "SoftBody group must be 0..15.");
                sb.Group = g;
            }
            if (args.Has("passGroups") || args.Has("passGroup"))
            {
                var mask = ParsePassGroupMask(args.Has("passGroups") ? args.GetRaw("passGroups") : args.GetRaw("passGroup"));
                if (sb.PassGroup != null)
                {
                    for (int i = 0; i < 16 && i < sb.PassGroup.Length; i++)
                        sb.PassGroup[i] = mask[i];
                }
            }
            if (args.Has("generateBendingLinks")) sb.GenerateBendingLinks = args.GetBool("generateBendingLinks", sb.GenerateBendingLinks);
            if (args.Has("bendingLinkDistance")) sb.BendingLinkDistance = args.GetInt("bendingLinkDistance", sb.BendingLinkDistance);
            if (args.Has("generateClusters")) sb.GenerateClusters = args.GetBool("generateClusters", sb.GenerateClusters);
            if (args.Has("clusterCount")) sb.ClusterCount = args.GetInt("clusterCount", sb.ClusterCount);
            if (args.Has("randomizeConstraints")) sb.RandomizeConstraints = args.GetBool("randomizeConstraints", sb.RandomizeConstraints);
            if (args.Has("totalMass")) sb.TotalMass = args.GetFloat("totalMass", sb.TotalMass);
            if (args.Has("margin")) sb.Margin = args.GetFloat("margin", sb.Margin);
            if (args.Has("aeroModel")) sb.AeroModel = args.GetInt("aeroModel", sb.AeroModel);

            // Apply config/cluster/iterations/materialParams from both nested objects and top-level keys
            ApplySoftBodyConfigArgs(sb, args);
            var cfg = args.GetArgs("config");
            if (cfg != null) ApplySoftBodyConfigArgs(sb, cfg);
            var cl = args.GetArgs("cluster");
            if (cl != null) ApplySoftBodyConfigArgs(sb, cl);
            var it = args.GetArgs("iterations");
            if (it != null) ApplySoftBodyConfigArgs(sb, it);
            var mp = args.GetArgs("materialParams");
            if (mp != null) ApplySoftBodyConfigArgs(sb, mp);
        }

        private static void ApplySoftBodyConfigArgs(IPXSoftBody sb, JsonArgs a)
        {
            if (a.Has("VCF")) sb.VCF = a.GetFloat("VCF", sb.VCF);
            if (a.Has("DP")) sb.DP = a.GetFloat("DP", sb.DP);
            if (a.Has("DG")) sb.DG = a.GetFloat("DG", sb.DG);
            if (a.Has("LF")) sb.LF = a.GetFloat("LF", sb.LF);
            if (a.Has("PR")) sb.PR = a.GetFloat("PR", sb.PR);
            if (a.Has("VC")) sb.VC = a.GetFloat("VC", sb.VC);
            if (a.Has("DF")) sb.DF = a.GetFloat("DF", sb.DF);
            if (a.Has("MT")) sb.MT = a.GetFloat("MT", sb.MT);
            if (a.Has("CHR")) sb.CHR = a.GetFloat("CHR", sb.CHR);
            if (a.Has("KHR")) sb.KHR = a.GetFloat("KHR", sb.KHR);
            if (a.Has("SHR")) sb.SHR = a.GetFloat("SHR", sb.SHR);
            if (a.Has("AHR")) sb.AHR = a.GetFloat("AHR", sb.AHR);
            if (a.Has("SRHR_CL")) sb.SRHR_CL = a.GetFloat("SRHR_CL", sb.SRHR_CL);
            if (a.Has("SKHR_CL")) sb.SKHR_CL = a.GetFloat("SKHR_CL", sb.SKHR_CL);
            if (a.Has("SSHR_CL")) sb.SSHR_CL = a.GetFloat("SSHR_CL", sb.SSHR_CL);
            if (a.Has("SR_SPLT_CL")) sb.SR_SPLT_CL = a.GetFloat("SR_SPLT_CL", sb.SR_SPLT_CL);
            if (a.Has("SK_SPLT_CL")) sb.SK_SPLT_CL = a.GetFloat("SK_SPLT_CL", sb.SK_SPLT_CL);
            if (a.Has("SS_SPLT_CL")) sb.SS_SPLT_CL = a.GetFloat("SS_SPLT_CL", sb.SS_SPLT_CL);
            if (a.Has("V_IT")) sb.V_IT = a.GetInt("V_IT", sb.V_IT);
            if (a.Has("P_IT")) sb.P_IT = a.GetInt("P_IT", sb.P_IT);
            if (a.Has("D_IT")) sb.D_IT = a.GetInt("D_IT", sb.D_IT);
            if (a.Has("C_IT")) sb.C_IT = a.GetInt("C_IT", sb.C_IT);
            if (a.Has("LST")) sb.LST = a.GetFloat("LST", sb.LST);
            if (a.Has("AST")) sb.AST = a.GetFloat("AST", sb.AST);
            if (a.Has("VST")) sb.VST = a.GetFloat("VST", sb.VST);
        }

        // =====================================================================
        // Resolvers & Enum/Mask Parsers
        // =====================================================================

        private static IPXBody ResolveNullableBody(PmxIndexMap map, object key)
        {
            if (key == null) return null;
            if (key is string s && string.IsNullOrWhiteSpace(s)) return null;
            if (JsonCodec.TryToInt(key, out int bi) && bi < 0) return null;
            return map.ResolveBodyObj(key);
        }

        private static int ResolveBodyArg(PmxIndexMap map, JsonArgs args)
        {
            object key = args.Has("body") ? args.GetRaw("body")
                : (args.Has("index") ? args.GetRaw("index") : args.GetRaw("name"));
            return map.ResolveBody(key);
        }

        private static int[] ResolveBodyIndicesArg(PmxIndexMap map, JsonArgs args)
        {
            var rawList = args.GetList("bodies") ?? args.GetList("indices");
            if (rawList != null && rawList.Count > 0)
            {
                var set = new HashSet<int>();
                var res = new List<int>(rawList.Count);
                for (int i = 0; i < rawList.Count; i++)
                {
                    int idx = map.ResolveBody(rawList[i]);
                    if (set.Add(idx)) res.Add(idx);
                }
                return res.ToArray();
            }
            if (args.Has("body") || args.Has("index") || args.Has("name"))
                return new[] { ResolveBodyArg(map, args) };
            return new int[0];
        }

        private static int ResolveJointArg(PmxIndexMap map, JsonArgs args)
        {
            object key = args.Has("joint") ? args.GetRaw("joint")
                : (args.Has("index") ? args.GetRaw("index") : args.GetRaw("name"));
            return map.ResolveJoint(key);
        }

        private static int[] ResolveJointIndicesArg(PmxIndexMap map, JsonArgs args, bool allowAllFallback)
        {
            var rawList = args.GetList("joints") ?? args.GetList("indices");
            if (rawList != null && rawList.Count > 0)
            {
                var set = new HashSet<int>();
                var res = new List<int>(rawList.Count);
                for (int i = 0; i < rawList.Count; i++)
                {
                    int idx = map.ResolveJoint(rawList[i]);
                    if (set.Add(idx)) res.Add(idx);
                }
                return res.ToArray();
            }
            if (args.Has("joint") || args.Has("index") || args.Has("name"))
                return new[] { ResolveJointArg(map, args) };
            if (allowAllFallback)
            {
                var all = new int[map.Pmx.Joint.Count];
                for (int i = 0; i < all.Length; i++) all[i] = i;
                return all;
            }
            throw new BridgeException("INVALID_PARAMS", "Provide 'joint', 'joints', or 'index'.");
        }

        private static int ResolveSoftBodyArg(PmxIndexMap map, JsonArgs args)
        {
            object key = args.Has("softbody") ? args.GetRaw("softbody")
                : (args.Has("index") ? args.GetRaw("index") : args.GetRaw("name"));
            return map.ResolveSoftBody(key);
        }

        private static int[] ResolveSoftBodyIndicesArg(PmxIndexMap map, JsonArgs args)
        {
            var rawList = args.GetList("softbodies") ?? args.GetList("indices");
            if (rawList != null && rawList.Count > 0)
            {
                var set = new HashSet<int>();
                var res = new List<int>(rawList.Count);
                for (int i = 0; i < rawList.Count; i++)
                {
                    int idx = map.ResolveSoftBody(rawList[i]);
                    if (set.Add(idx)) res.Add(idx);
                }
                return res.ToArray();
            }
            if (args.Has("softbody") || args.Has("index") || args.Has("name"))
                return new[] { ResolveSoftBodyArg(map, args) };
            return new int[0];
        }

        /// <summary>
        /// Parses either a 16-element bool array ([true, false, ...]) OR an array of
        /// non-collision group indices ([0, 1, 15]).
        /// </summary>
        private static bool[] ParsePassGroupMask(object raw)
        {
            var mask = new bool[16];
            if (raw == null) return mask;
            if (raw is bool[] ba)
            {
                for (int i = 0; i < 16 && i < ba.Length; i++) mask[i] = ba[i];
                return mask;
            }
            if (raw is System.Collections.IEnumerable en && !(raw is string))
            {
                var items = new List<object>();
                bool hasBool = false;
                foreach (var it in en)
                {
                    items.Add(it);
                    if (it is bool) hasBool = true;
                }
                if (hasBool || (items.Count == 16 && AllBoolLike(items)))
                {
                    for (int i = 0; i < 16 && i < items.Count; i++)
                    {
                        JsonCodec.TryToBool(items[i], out bool b);
                        mask[i] = b;
                    }
                }
                else
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (JsonCodec.TryToInt(items[i], out int g) && g >= 0 && g < 16)
                            mask[g] = true;
                    }
                }
            }
            return mask;
        }

        private static bool AllBoolLike(List<object> items)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] is bool) continue;
                if (JsonCodec.TryToInt(items[i], out int n) && (n == 0 || n == 1)) continue;
                return false;
            }
            return true;
        }

        private static int[] PassGroupToIndices(bool[] pg)
        {
            if (pg == null) return new int[0];
            var list = new List<int>();
            for (int i = 0; i < pg.Length && i < 16; i++)
            {
                if (pg[i]) list.Add(i);
            }
            return list.ToArray();
        }

        private static bool[] CloneBoolArray16(bool[] pg)
        {
            var arr = new bool[16];
            if (pg != null)
            {
                for (int i = 0; i < 16 && i < pg.Length; i++) arr[i] = pg[i];
            }
            return arr;
        }

        private static BodyMode ParseBodyMode(object raw)
        {
            if (raw == null) return BodyMode.Static;
            if (JsonCodec.TryToInt(raw, out int n) && n >= 0 && n <= 2) return (BodyMode)n;
            string s = raw.ToString().Trim().ToLowerInvariant();
            switch (s)
            {
                case "static": case "bone": case "0": return BodyMode.Static;
                case "dynamic": case "physics": case "1": return BodyMode.Dynamic;
                case "dynamicwithbone": case "dynamic_with_bone": case "hybrid": case "2": return BodyMode.DynamicWithBone;
                default:
                    throw new BridgeException("INVALID_PARAMS", "Invalid body mode '" + raw + "'. Expected Static|Dynamic|DynamicWithBone.");
            }
        }

        private static BodyBoxKind ParseBoxKind(object raw)
        {
            if (raw == null) return BodyBoxKind.Sphere;
            if (JsonCodec.TryToInt(raw, out int n) && n >= 0 && n <= 2) return (BodyBoxKind)n;
            string s = raw.ToString().Trim().ToLowerInvariant();
            switch (s)
            {
                case "sphere": case "0": return BodyBoxKind.Sphere;
                case "box": case "1": return BodyBoxKind.Box;
                case "capsule": case "2": return BodyBoxKind.Capsule;
                default:
                    throw new BridgeException("INVALID_PARAMS", "Invalid boxKind '" + raw + "'. Expected sphere|box|capsule.");
            }
        }

        private static JointKind ParseJointKind(object raw)
        {
            if (raw == null) return JointKind.Sp6DOF;
            if (JsonCodec.TryToInt(raw, out int n) && n >= 0 && n <= 5) return (JointKind)n;
            string s = raw.ToString().Trim().ToLowerInvariant();
            switch (s)
            {
                case "sp6dof": case "spring6dof": case "0": return JointKind.Sp6DOF;
                case "g6dof": case "generic6dof": case "1": return JointKind.G6DOF;
                case "p2p": case "point2point": case "2": return JointKind.P2P;
                case "conetwist": case "cone_twist": case "3": return JointKind.ConeTwist;
                case "slider": case "4": return JointKind.Slider;
                case "hinge": case "5": return JointKind.Hinge;
                default:
                    throw new BridgeException("INVALID_PARAMS", "Invalid joint kind '" + raw + "'. Expected 0..5 or Sp6DOF|G6DOF|P2P|ConeTwist|Slider|Hinge.");
            }
        }

        private static SoftBodyShape ParseSoftBodyShape(object raw)
        {
            if (raw == null) return SoftBodyShape.TriMesh;
            if (JsonCodec.TryToInt(raw, out int n) && n >= 0 && n <= 1) return (SoftBodyShape)n;
            string s = raw.ToString().Trim().ToLowerInvariant();
            switch (s)
            {
                case "trimesh": case "mesh": case "0": return SoftBodyShape.TriMesh;
                case "rope": case "1": return SoftBodyShape.Rope;
                default:
                    throw new BridgeException("INVALID_PARAMS", "Invalid softbody shape '" + raw + "'. Expected TriMesh|Rope.");
            }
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
    }
}
