using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using PEPlugin.Pmx;
using PmxAgentBridge.Server;

namespace PmxAgentBridge.Core
{
    internal sealed class ReferenceEqualityComparer<T> : IEqualityComparer<T> where T : class
    {
        public static readonly ReferenceEqualityComparer<T> Instance = new ReferenceEqualityComparer<T>();

        public bool Equals(T x, T y)
        {
            return ReferenceEquals(x, y);
        }

        public int GetHashCode(T obj)
        {
            return obj == null ? 0 : RuntimeHelpers.GetHashCode(obj);
        }
    }

    /// <summary>
    /// O(N) dictionary index maps for all 9 PMX entity collections plus name/index resolvers.
    /// Avoids O(N^2) IndexOf() scans over reference-linked IPXPmx graphs.
    /// </summary>
    public sealed class PmxIndexMap
    {
        public IPXPmx Pmx { get; }

        public Dictionary<IPXVertex, int> VertexIndex { get; }
        public Dictionary<IPXMaterial, int> MaterialIndex { get; }
        public Dictionary<IPXBone, int> BoneIndex { get; }
        public Dictionary<IPXMorph, int> MorphIndex { get; }
        public Dictionary<IPXNode, int> NodeIndex { get; }
        public Dictionary<IPXBody, int> BodyIndex { get; }
        public Dictionary<IPXJoint, int> JointIndex { get; }
        public Dictionary<IPXSoftBody, int> SoftBodyIndex { get; }

        public int[] MaterialFaceStart { get; }
        public int[] MaterialFaceCount { get; }
        public int TotalFaceCount { get; }

        private Dictionary<IPXFace, int> _faceIndex;
        private Dictionary<IPXFace, int> _faceMaterialIndex;
        private List<IPXFace> _allFaces;

        private PmxIndexMap(IPXPmx pmx)
        {
            Pmx = pmx ?? throw new ArgumentNullException(nameof(pmx));

            int vc = pmx.Vertex?.Count ?? 0;
            VertexIndex = new Dictionary<IPXVertex, int>(vc, ReferenceEqualityComparer<IPXVertex>.Instance);
            for (int i = 0; i < vc; i++)
            {
                var v = pmx.Vertex[i];
                if (v != null) VertexIndex[v] = i;
            }

            int mc = pmx.Material?.Count ?? 0;
            MaterialIndex = new Dictionary<IPXMaterial, int>(mc, ReferenceEqualityComparer<IPXMaterial>.Instance);
            MaterialFaceStart = new int[mc];
            MaterialFaceCount = new int[mc];
            int faceCursor = 0;
            for (int i = 0; i < mc; i++)
            {
                var m = pmx.Material[i];
                if (m != null) MaterialIndex[m] = i;
                MaterialFaceStart[i] = faceCursor;
                int fc = m?.Faces?.Count ?? 0;
                MaterialFaceCount[i] = fc;
                faceCursor += fc;
            }
            TotalFaceCount = faceCursor;

            int bc = pmx.Bone?.Count ?? 0;
            BoneIndex = new Dictionary<IPXBone, int>(bc, ReferenceEqualityComparer<IPXBone>.Instance);
            for (int i = 0; i < bc; i++)
            {
                var b = pmx.Bone[i];
                if (b != null) BoneIndex[b] = i;
            }

            int moc = pmx.Morph?.Count ?? 0;
            MorphIndex = new Dictionary<IPXMorph, int>(moc, ReferenceEqualityComparer<IPXMorph>.Instance);
            for (int i = 0; i < moc; i++)
            {
                var mo = pmx.Morph[i];
                if (mo != null) MorphIndex[mo] = i;
            }

            int nc = pmx.Node?.Count ?? 0;
            NodeIndex = new Dictionary<IPXNode, int>(nc, ReferenceEqualityComparer<IPXNode>.Instance);
            for (int i = 0; i < nc; i++)
            {
                var n = pmx.Node[i];
                if (n != null) NodeIndex[n] = i;
            }

            int rbc = pmx.Body?.Count ?? 0;
            BodyIndex = new Dictionary<IPXBody, int>(rbc, ReferenceEqualityComparer<IPXBody>.Instance);
            for (int i = 0; i < rbc; i++)
            {
                var rb = pmx.Body[i];
                if (rb != null) BodyIndex[rb] = i;
            }

            int jc = pmx.Joint?.Count ?? 0;
            JointIndex = new Dictionary<IPXJoint, int>(jc, ReferenceEqualityComparer<IPXJoint>.Instance);
            for (int i = 0; i < jc; i++)
            {
                var j = pmx.Joint[i];
                if (j != null) JointIndex[j] = i;
            }

            int sbc = pmx.SoftBody?.Count ?? 0;
            SoftBodyIndex = new Dictionary<IPXSoftBody, int>(sbc, ReferenceEqualityComparer<IPXSoftBody>.Instance);
            for (int i = 0; i < sbc; i++)
            {
                var sb = pmx.SoftBody[i];
                if (sb != null) SoftBodyIndex[sb] = i;
            }
        }

        public static PmxIndexMap Build(IPXPmx pmx)
        {
            return new PmxIndexMap(pmx);
        }

        public Dictionary<IPXFace, int> FaceIndex
        {
            get
            {
                EnsureFaceMaps();
                return _faceIndex;
            }
        }

        public Dictionary<IPXFace, int> FaceMaterialIndex
        {
            get
            {
                EnsureFaceMaps();
                return _faceMaterialIndex;
            }
        }

        public List<IPXFace> AllFaces
        {
            get
            {
                EnsureFaceMaps();
                return _allFaces;
            }
        }

        private void EnsureFaceMaps()
        {
            if (_faceIndex != null) return;
            _faceIndex = new Dictionary<IPXFace, int>(TotalFaceCount, ReferenceEqualityComparer<IPXFace>.Instance);
            _faceMaterialIndex = new Dictionary<IPXFace, int>(TotalFaceCount, ReferenceEqualityComparer<IPXFace>.Instance);
            _allFaces = new List<IPXFace>(TotalFaceCount);

            int mc = Pmx.Material?.Count ?? 0;
            int idx = 0;
            for (int mi = 0; mi < mc; mi++)
            {
                var faces = Pmx.Material[mi]?.Faces;
                if (faces == null) continue;
                for (int fi = 0; fi < faces.Count; fi++)
                {
                    var face = faces[fi];
                    _allFaces.Add(face);
                    if (face != null)
                    {
                        _faceIndex[face] = idx;
                        _faceMaterialIndex[face] = mi;
                    }
                    idx++;
                }
            }
        }

        public bool TryResolveGlobalFaceIndex(int globalIndex, out int materialIndex, out int localFaceIndex)
        {
            materialIndex = -1;
            localFaceIndex = -1;
            if (globalIndex < 0 || globalIndex >= TotalFaceCount)
                return false;

            int lo = 0;
            int hi = MaterialFaceStart.Length - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                int start = MaterialFaceStart[mid];
                int end = start + MaterialFaceCount[mid];
                if (globalIndex < start)
                    hi = mid - 1;
                else if (globalIndex >= end)
                    lo = mid + 1;
                else
                {
                    materialIndex = mid;
                    localFaceIndex = globalIndex - start;
                    return true;
                }
            }
            return false;
        }

        public int IndexOf(IPXVertex v) => (v != null && VertexIndex.TryGetValue(v, out int idx)) ? idx : -1;
        public int IndexOf(IPXMaterial m) => (m != null && MaterialIndex.TryGetValue(m, out int idx)) ? idx : -1;
        public int IndexOf(IPXBone b) => (b != null && BoneIndex.TryGetValue(b, out int idx)) ? idx : -1;
        public int IndexOf(IPXMorph m) => (m != null && MorphIndex.TryGetValue(m, out int idx)) ? idx : -1;
        public int IndexOf(IPXNode n) => (n != null && NodeIndex.TryGetValue(n, out int idx)) ? idx : -1;
        public int IndexOf(IPXBody b) => (b != null && BodyIndex.TryGetValue(b, out int idx)) ? idx : -1;
        public int IndexOf(IPXJoint j) => (j != null && JointIndex.TryGetValue(j, out int idx)) ? idx : -1;
        public int IndexOf(IPXSoftBody sb) => (sb != null && SoftBodyIndex.TryGetValue(sb, out int idx)) ? idx : -1;
        public int IndexOf(IPXFace f) => (f != null && FaceIndex.TryGetValue(f, out int idx)) ? idx : -1;

        public int ResolveBone(object key, bool throwIfNotFound = true)
            => ResolveEntity("bone", Pmx.Bone, key, b => b.Name, b => b.NameE, throwIfNotFound);

        public int ResolveMaterial(object key, bool throwIfNotFound = true)
            => ResolveEntity("material", Pmx.Material, key, m => m.Name, m => m.NameE, throwIfNotFound);

        public int ResolveMorph(object key, bool throwIfNotFound = true)
            => ResolveEntity("morph", Pmx.Morph, key, m => m.Name, m => m.NameE, throwIfNotFound);

        public int ResolveBody(object key, bool throwIfNotFound = true)
            => ResolveEntity("body", Pmx.Body, key, b => b.Name, b => b.NameE, throwIfNotFound);

        public int ResolveJoint(object key, bool throwIfNotFound = true)
            => ResolveEntity("joint", Pmx.Joint, key, j => j.Name, j => j.NameE, throwIfNotFound);

        public int ResolveDisplay(object key, bool throwIfNotFound = true)
            => ResolveEntity("display", Pmx.Node, key, n => n.Name, n => n.NameE, throwIfNotFound);

        public int ResolveSoftBody(object key, bool throwIfNotFound = true)
            => ResolveEntity("softbody", Pmx.SoftBody, key, sb => sb.Name, sb => sb.NameE, throwIfNotFound);

        public IPXBone ResolveBoneObj(object key, bool throwIfNotFound = true)
        {
            int idx = ResolveBone(key, throwIfNotFound);
            return idx >= 0 ? Pmx.Bone[idx] : null;
        }

        public IPXMaterial ResolveMaterialObj(object key, bool throwIfNotFound = true)
        {
            int idx = ResolveMaterial(key, throwIfNotFound);
            return idx >= 0 ? Pmx.Material[idx] : null;
        }

        public IPXMorph ResolveMorphObj(object key, bool throwIfNotFound = true)
        {
            int idx = ResolveMorph(key, throwIfNotFound);
            return idx >= 0 ? Pmx.Morph[idx] : null;
        }

        public IPXBody ResolveBodyObj(object key, bool throwIfNotFound = true)
        {
            int idx = ResolveBody(key, throwIfNotFound);
            return idx >= 0 ? Pmx.Body[idx] : null;
        }

        public IPXJoint ResolveJointObj(object key, bool throwIfNotFound = true)
        {
            int idx = ResolveJoint(key, throwIfNotFound);
            return idx >= 0 ? Pmx.Joint[idx] : null;
        }

        public IPXNode ResolveDisplayObj(object key, bool throwIfNotFound = true)
        {
            int idx = ResolveDisplay(key, throwIfNotFound);
            return idx >= 0 ? Pmx.Node[idx] : null;
        }

        private static int ResolveEntity<T>(
            string kind,
            IList<T> list,
            object key,
            Func<T, string> getName,
            Func<T, string> getNameE,
            bool throwIfNotFound) where T : class
        {
            if (key == null || list == null)
            {
                if (throwIfNotFound)
                    throw new BridgeException("NOT_FOUND", "Missing " + kind + " identifier.");
                return -1;
            }

            // 1. Direct integer index (or numeric string)
            if (!(key is string) && JsonCodec.TryToInt(key, out int directIdx))
            {
                if (directIdx >= 0 && directIdx < list.Count)
                    return directIdx;
                if (throwIfNotFound)
                    throw new BridgeException("OUT_OF_RANGE", kind + " index " + directIdx + " out of range [0.." + (list.Count - 1) + "].");
                return -1;
            }

            var str = key.ToString();
            if (string.IsNullOrEmpty(str))
            {
                if (throwIfNotFound)
                    throw new BridgeException("NOT_FOUND", "Empty " + kind + " identifier.");
                return -1;
            }

            // 2. Exact name match (JP or EN) first, before numeric-string fallback,
            //    so a bone literally named "0" still matches by name if present.
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                if (item == null) continue;
                if (string.Equals(getName(item), str, StringComparison.Ordinal) ||
                    string.Equals(getNameE(item), str, StringComparison.Ordinal))
                    return i;
            }

            // 3. Case-insensitive name match (JP or EN)
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                if (item == null) continue;
                if (string.Equals(getName(item), str, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(getNameE(item), str, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            // 4. Numeric string fallback (e.g. "$root.index" or CLI "--bone 12")
            if (JsonCodec.TryToInt(str, out int parsedIdx))
            {
                if (parsedIdx >= 0 && parsedIdx < list.Count)
                    return parsedIdx;
                if (throwIfNotFound)
                    throw new BridgeException("OUT_OF_RANGE", kind + " index " + parsedIdx + " out of range [0.." + (list.Count - 1) + "].");
                return -1;
            }

            if (throwIfNotFound)
                throw new BridgeException("NOT_FOUND", "Could not find " + kind + " '" + str + "'.");
            return -1;
        }
    }
}
