export interface SyntheticPmxOptions {
  encoding?: "UTF16" | "UTF8";
  indexSize?: 1 | 2 | 4;
}

class BinaryWriter {
  private chunks: Buffer[] = [];

  u8(v: number): void {
    const b = Buffer.alloc(1);
    b.writeUInt8(v, 0);
    this.chunks.push(b);
  }

  i8(v: number): void {
    const b = Buffer.alloc(1);
    b.writeInt8(v, 0);
    this.chunks.push(b);
  }

  u16(v: number): void {
    const b = Buffer.alloc(2);
    b.writeUInt16LE(v, 0);
    this.chunks.push(b);
  }

  i16(v: number): void {
    const b = Buffer.alloc(2);
    b.writeInt16LE(v, 0);
    this.chunks.push(b);
  }

  i32(v: number): void {
    const b = Buffer.alloc(4);
    b.writeInt32LE(v, 0);
    this.chunks.push(b);
  }

  f32(v: number): void {
    const b = Buffer.alloc(4);
    b.writeFloatLE(v, 0);
    this.chunks.push(b);
  }

  vec2(a: number, b: number): void {
    this.f32(a);
    this.f32(b);
  }

  vec3(a: number, b: number, c: number): void {
    this.f32(a);
    this.f32(b);
    this.f32(c);
  }

  vec4(a: number, b: number, c: number, d: number): void {
    this.f32(a);
    this.f32(b);
    this.f32(c);
    this.f32(d);
  }

  ascii(s: string): void {
    this.chunks.push(Buffer.from(s, "ascii"));
  }

  text(s: string, encoding: "UTF16" | "UTF8"): void {
    const buf = encoding === "UTF16" ? Buffer.from(s, "utf16le") : Buffer.from(s, "utf8");
    this.i32(buf.length);
    this.chunks.push(buf);
  }

  vertexIndex(v: number, size: number): void {
    if (size === 1) this.u8(v);
    else if (size === 2) this.u16(v);
    else this.i32(v);
  }

  signedIndex(v: number, size: number): void {
    if (size === 1) this.i8(v);
    else if (size === 2) this.i16(v);
    else this.i32(v);
  }

  toBuffer(): Buffer {
    return Buffer.concat(this.chunks);
  }
}

/**
 * Builds a valid synthetic PMX 2.1 binary buffer containing:
 * - 6 vertices (BDEF1, BDEF2, BDEF4, SDEF, QDEF, plus 1 unnormalized BDEF4 vertex)
 * - 3 faces (2 valid across 2 materials + 1 degenerate zero-area face)
 * - 2 textures (tex/body.png, tex/missing.png)
 * - 2 materials (Body, Hair)
 * - 5 bones (Root, Center, Head, FootIK with IK link + limits, HairTip afterPhysics)
 * - 4 morphs (Vertex morph "Smile", Bone morph "Tilt", Material morph "Flash", Group morph "Combo")
 * - 3 display frames (Root, Exp, HairFrame)
 * - 3 rigid bodies (Static on Head, Dynamic on HairTip, Orphan body with boneIndex=-1)
 * - 2 joints (Connected Body0-Body1, Orphan joint Body0 -> -1)
 * - 1 PMX 2.1 SoftBody (TriMesh on Hair material with 1 anchor and 2 pins)
 */
export function buildSyntheticPmx21(opts: SyntheticPmxOptions = {}): Buffer {
  const enc = opts.encoding ?? "UTF16";
  const sz = opts.indexSize ?? 2;
  const w = new BinaryWriter();

  // Header
  w.ascii("PMX ");
  w.f32(2.1);
  w.u8(8);
  w.u8(enc === "UTF8" ? 1 : 0); // encoding
  w.u8(1); // uvaCount = 1
  w.u8(sz); // vertexIndexSize
  w.u8(sz); // textureIndexSize
  w.u8(sz); // materialIndexSize
  w.u8(sz); // boneIndexSize
  w.u8(sz); // morphIndexSize
  w.u8(sz); // bodyIndexSize

  // Model info
  w.text("テストモデル", enc);
  w.text("TestModel", enc);
  w.text("Synthetic PMX 2.1 fixture for automated parser & L0-L3 query verification.", enc);
  w.text("English comment.", enc);

  // Vertices (6)
  w.i32(6);
  // v0: BDEF1 on bone 0
  w.vec3(0, 0, 0); w.vec3(0, 1, 0); w.vec2(0, 0); w.vec4(1, 0, 0, 1);
  w.u8(0); w.signedIndex(0, sz); w.f32(1.0);

  // v1: BDEF2 on bone 0 & 1 (0.6 / 0.4)
  w.vec3(2, 0, 0); w.vec3(0, 1, 0); w.vec2(1, 0); w.vec4(0, 1, 0, 1);
  w.u8(1); w.signedIndex(0, sz); w.signedIndex(1, sz); w.f32(0.6); w.f32(1.0);

  // v2: BDEF4 on bones 0,1,2,-1 (0.25, 0.5, 0.25, 0)
  w.vec3(0, 4, 0); w.vec3(0, 0, -1); w.vec2(0.5, 1); w.vec4(0, 0, 1, 1);
  w.u8(2);
  w.signedIndex(0, sz); w.signedIndex(1, sz); w.signedIndex(2, sz); w.signedIndex(-1, sz);
  w.f32(0.25); w.f32(0.5); w.f32(0.25); w.f32(0.0);
  w.f32(1.0);

  // v3: SDEF on bones 2 & 4
  w.vec3(0, 15, 0); w.vec3(0, 1, 0); w.vec2(0, 0); w.vec4(0, 0, 0, 1);
  w.u8(3);
  w.signedIndex(2, sz); w.signedIndex(4, sz); w.f32(0.5);
  w.vec3(0, 14, 0); w.vec3(-1, 14, 0); w.vec3(1, 14, 0);
  w.f32(1.0);

  // v4: QDEF on bones 2,4,-1,-1 (0.4, 0.6, 0, 0)
  w.vec3(1, 16, 1); w.vec3(0, 1, 0); w.vec2(1, 1); w.vec4(0, 0, 0, 1);
  w.u8(4);
  w.signedIndex(2, sz); w.signedIndex(4, sz); w.signedIndex(-1, sz); w.signedIndex(-1, sz);
  w.f32(0.4); w.f32(0.6); w.f32(0); w.f32(0);
  w.f32(1.0);

  // v5: BDEF4 intentionally unnormalized (sum = 0.7) for diagnostics test
  w.vec3(-1, 16, 1); w.vec3(0, 1, 0); w.vec2(0, 1); w.vec4(0, 0, 0, 1);
  w.u8(2);
  w.signedIndex(4, sz); w.signedIndex(-1, sz); w.signedIndex(-1, sz); w.signedIndex(-1, sz);
  w.f32(0.7); w.f32(0); w.f32(0); w.f32(0);
  w.f32(1.0);

  // Surfaces / Faces (3 triangles = 9 indices)
  w.i32(9);
  // Face 0 (Mat 0: Body): v0, v1, v2
  w.vertexIndex(0, sz); w.vertexIndex(1, sz); w.vertexIndex(2, sz);
  // Face 1 (Mat 1: Hair): v3, v4, v5
  w.vertexIndex(3, sz); w.vertexIndex(4, sz); w.vertexIndex(5, sz);
  // Face 2 (Mat 1: Hair - degenerate triangle v3, v3, v4)
  w.vertexIndex(3, sz); w.vertexIndex(3, sz); w.vertexIndex(4, sz);

  // Textures (2)
  w.i32(2);
  w.text("body.png", enc);
  w.text("missing_hair.png", enc);

  // Materials (2)
  w.i32(2);
  // Mat 0: Body (1 face = 3 indices)
  w.text("体", enc); w.text("Body", enc);
  w.vec4(1, 0.9, 0.85, 1); w.vec3(0.2, 0.2, 0.2); w.f32(5.0); w.vec3(0.5, 0.5, 0.5);
  w.u8(0x1f); // bothDraw + shadows + edge
  w.vec4(0, 0, 0, 1); w.f32(1.0);
  w.signedIndex(0, sz); // tex body.png
  w.signedIndex(-1, sz); // sphere none
  w.u8(0); // sphereMode none
  w.u8(1); w.u8(0); // shared toon01.bmp
  w.text("body memo", enc);
  w.i32(3);

  // Mat 1: Hair (2 faces = 6 indices)
  w.text("髪", enc); w.text("Hair", enc);
  w.vec4(0.2, 0.3, 0.8, 0.95); w.vec3(0.4, 0.4, 0.4); w.f32(10.0); w.vec3(0.3, 0.3, 0.4);
  w.u8(0x10); // edge only, not bothDraw
  w.vec4(0, 0, 0, 1); w.f32(1.0);
  w.signedIndex(1, sz); // tex missing_hair.png
  w.signedIndex(-1, sz);
  w.u8(0);
  w.u8(1); w.u8(1); // toon02.bmp
  w.text("", enc);
  w.i32(6);

  // Bones (5)
  w.i32(5);
  // Bone 0: Root (parent -1)
  w.text("全ての親", enc); w.text("Root", enc);
  w.vec3(0, 0, 0); w.signedIndex(-1, sz); w.i32(0);
  w.u16(0x0002 | 0x0004 | 0x0008 | 0x0010); // R, T, V, C
  w.vec3(0, 1, 0);

  // Bone 1: Center (parent 0)
  w.text("センター", enc); w.text("Center", enc);
  w.vec3(0, 8, 0); w.signedIndex(0, sz); w.i32(0);
  w.u16(0x0002 | 0x0004 | 0x0008 | 0x0010);
  w.vec3(0, 2, 0);

  // Bone 2: Head (parent 1)
  w.text("頭", enc); w.text("Head", enc);
  w.vec3(0, 15, 0); w.signedIndex(1, sz); w.i32(0);
  w.u16(0x0002 | 0x0008 | 0x0010);
  w.vec3(0, 1, 0);

  // Bone 3: FootIK (parent 0, IK targeting bone 1 with 1 link to bone 2)
  w.text("左足ＩＫ", enc); w.text("LeftFootIK", enc);
  w.vec3(1, 0, 0); w.signedIndex(0, sz); w.i32(0);
  w.u16(0x0002 | 0x0004 | 0x0008 | 0x0010 | 0x0020);
  w.vec3(0, 0, 1);
  // IK block
  w.signedIndex(1, sz); // target
  w.i32(40); // loopCount
  w.f32(2.0); // angleLimit rad
  w.i32(1); // 1 link
  w.signedIndex(2, sz); w.u8(1); w.vec3(-1.5, 0, 0); w.vec3(-0.01, 0, 0);

  // Bone 4: HairTip (parent 2, afterPhysics)
  w.text("髪先", enc); w.text("HairTip", enc);
  w.vec3(0, 16, 1); w.signedIndex(2, sz); w.i32(1);
  w.u16(0x0002 | 0x0008 | 0x1000); // R, V, AfterPhysics
  w.vec3(0, -1, 0);

  // Morphs (4)
  w.i32(4);
  // Morph 0: Vertex morph "笑い" (panel 2 = eye)
  w.text("笑い", enc); w.text("Smile", enc);
  w.u8(2); w.u8(1); w.i32(2);
  w.vertexIndex(3, sz); w.vec3(0, 0.5, 0);
  w.vertexIndex(4, sz); w.vec3(0.3, 0.4, 0);

  // Morph 1: Bone morph "傾き" (panel 4 = other)
  w.text("傾き", enc); w.text("Tilt", enc);
  w.u8(4); w.u8(2); w.i32(1);
  w.signedIndex(2, sz); w.vec3(0, 0.2, 0); w.vec4(0, 0, 0.1, 0.995);

  // Morph 2: Material morph "発光" (panel 4 = other)
  w.text("発光", enc); w.text("Glow", enc);
  w.u8(4); w.u8(8); w.i32(1);
  w.signedIndex(1, sz); w.u8(1);
  w.vec4(0.1, 0.1, 0.1, 0); w.vec3(0, 0, 0); w.f32(0); w.vec3(0.5, 0.5, 0.5);
  w.vec4(0, 0, 0, 0); w.f32(0); w.vec4(0, 0, 0, 0); w.vec4(0, 0, 0, 0); w.vec4(0, 0, 0, 0);

  // Morph 3: Group morph "コンボ" (panel 3 = lip)
  w.text("コンボ", enc); w.text("Combo", enc);
  w.u8(3); w.u8(0); w.i32(2);
  w.signedIndex(0, sz); w.f32(1.0);
  w.signedIndex(1, sz); w.f32(0.5);

  // Display Frames (3)
  w.i32(3);
  // Frame 0: Root (special)
  w.text("Root", enc); w.text("Root", enc);
  w.u8(1); w.i32(1);
  w.u8(0); w.signedIndex(0, sz);

  // Frame 1: 表情 (special)
  w.text("表情", enc); w.text("Exp", enc);
  w.u8(1); w.i32(2);
  w.u8(1); w.signedIndex(0, sz);
  w.u8(1); w.signedIndex(3, sz);

  // Frame 2: Hair (custom)
  w.text("髪枠", enc); w.text("HairFrame", enc);
  w.u8(0); w.i32(2);
  w.u8(0); w.signedIndex(2, sz);
  w.u8(0); w.signedIndex(4, sz);

  // Rigid Bodies (3)
  w.i32(3);
  // Body 0: HeadCol (Static, bone 2, group 1)
  w.text("頭剛体", enc); w.text("HeadCol", enc);
  w.signedIndex(2, sz); w.u8(1); w.u16(0xffff); w.u8(0);
  w.vec3(1.0, 1.0, 1.0); w.vec3(0, 15, 0); w.vec3(0, 0, 0);
  w.f32(1.0); w.f32(0.5); w.f32(0.5); w.f32(0.0); w.f32(0.5); w.u8(0);

  // Body 1: HairDyn (Dynamic, bone 4, group 2)
  w.text("髪剛体", enc); w.text("HairDyn", enc);
  w.signedIndex(4, sz); w.u8(2); w.u16(0xfffe); w.u8(2);
  w.vec3(0.4, 1.2, 0.4); w.vec3(0, 16, 1); w.vec3(0, 0, 0);
  w.f32(0.5); w.f32(0.6); w.f32(0.6); w.f32(0.0); w.f32(0.5); w.u8(1);

  // Body 2: OrphanBody (DynamicWithBone, bone -1, group 3)
  w.text("孤立剛体", enc); w.text("OrphanBody", enc);
  w.signedIndex(-1, sz); w.u8(3); w.u16(0xffff); w.u8(1);
  w.vec3(0.5, 0.5, 0.5); w.vec3(5, 5, 5); w.vec3(0, 0, 0);
  w.f32(1.0); w.f32(0.5); w.f32(0.5); w.f32(0.0); w.f32(0.5); w.u8(2);

  // Joints (2)
  w.i32(2);
  // Joint 0: Head->Hair (Body 0 -> Body 1)
  w.text("髪ジョイント", enc); w.text("HairJoint", enc);
  w.u8(0); w.signedIndex(0, sz); w.signedIndex(1, sz);
  w.vec3(0, 15.5, 0.5); w.vec3(0, 0, 0);
  w.vec3(0, 0, 0); w.vec3(0, 0, 0);
  w.vec3(-0.3, -0.3, -0.3); w.vec3(0.3, 0.3, 0.3);
  w.vec3(0, 0, 0); w.vec3(10, 10, 10);

  // Joint 1: OrphanJoint (Body 0 -> -1)
  w.text("孤立ジョイント", enc); w.text("OrphanJoint", enc);
  w.u8(0); w.signedIndex(0, sz); w.signedIndex(-1, sz);
  w.vec3(0, 15, 0); w.vec3(0, 0, 0);
  w.vec3(0, 0, 0); w.vec3(0, 0, 0);
  w.vec3(0, 0, 0); w.vec3(0, 0, 0);
  w.vec3(0, 0, 0); w.vec3(0, 0, 0);

  // SoftBodies (1 - PMX 2.1)
  w.i32(1);
  w.text("髪ソフト", enc); w.text("HairSoft", enc);
  w.u8(0); // TriMesh
  w.signedIndex(1, sz); // material Hair
  w.u8(4); // group
  w.u16(0xffff); // nonCollisionMask
  w.u8(0x03); // flags
  w.i32(2); // bLinkDistance
  w.i32(4); // clusterCount
  w.f32(1.5); // totalMass
  w.f32(0.05); // margin
  w.i32(0); // aeroModel
  for (let i = 0; i < 12; i++) w.f32(0.1 * (i + 1)); // config
  for (let i = 0; i < 6; i++) w.f32(0.2 * (i + 1)); // cluster
  w.i32(1); w.i32(2); w.i32(3); w.i32(4); // iterations
  w.f32(0.9); w.f32(0.8); w.f32(0.7); // material params
  // 1 anchor
  w.i32(1);
  w.signedIndex(0, sz); w.vertexIndex(3, sz); w.u8(1);
  // 2 pins
  w.i32(2);
  w.vertexIndex(3, sz); w.vertexIndex(4, sz);

  return w.toBuffer();
}
