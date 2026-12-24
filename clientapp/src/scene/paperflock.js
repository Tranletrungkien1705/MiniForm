// Spring morning made of paper: every filled form lifts off the pile, folds into a crane and joins the flock.
// The big coloured cranes are the forms of this workspace (more answers = bigger crane); the small ones gather into the outline of a form and scatter again.
import {
  BackSide, BufferAttribute, BufferGeometry, Color, CylinderGeometry, DoubleSide, Euler, Group, InstancedBufferAttribute, InstancedMesh, Matrix4, Mesh, MeshBasicMaterial, MeshStandardMaterial, PlaneGeometry,
  Quaternion, ShaderMaterial, SphereGeometry, Sprite, SpriteMaterial, Vector2, Vector3,
} from 'three';
import { mergeGeometries } from 'three/examples/jsm/utils/BufferGeometryUtils.js';
import { clamp, noise, paint, rnd } from './stage.js';

const INK = ['#903d8b', '#e0567c', '#f2a03d', '#2f8f9d', '#5b6ccf', '#d9483b', '#4f9a57', '#b85fb0'];

/** Folded crane, nose towards +x, wings along z. Attribute w: signed distance along the wing (drives the flap). */
function crane() {
  const p = []; const w = []; const uv = [];
  const tri = (...v) => v.forEach(([x, y, z]) => { p.push(x, y, z); w.push(Math.abs(z) > 0.09 ? z : 0); uv.push(x * 0.5 + 0.5, z * 0.4 + 0.5 + y * 0.2); });
  const back = [-0.34, 0.12, 0]; const front = [0.3, 0.14, 0]; const keel = [0, -0.2, 0]; const ridge = [0, 0.2, 0];
  for (const s of [1, -1]) {
    const side = [0, 0.02, 0.09 * s]; tri(front, side, keel); tri(back, keel, side); tri(front, ridge, side); tri(back, side, ridge);
    const elbowA = [0.2, 0.17, 0.5 * s]; const elbowB = [-0.26, 0.15, 0.46 * s]; const tip = [-0.12, 0.12, 1.12 * s];
    tri([0.26, 0.12, 0.04 * s], elbowA, [-0.02, 0.17, 0.05 * s]); tri([-0.02, 0.17, 0.05 * s], elbowA, elbowB); tri([-0.02, 0.17, 0.05 * s], elbowB, [-0.3, 0.1, 0.04 * s]); tri(elbowA, tip, elbowB);
    tri(front, [0.62, 0.52, 0], [0.24, 0, 0.05 * s]); tri([0.62, 0.52, 0], [0.86, 0.4, 0], [0.64, 0.42, 0.03 * s]); // neck, beak
    tri(back, [-0.24, 0, 0.05 * s], [-0.92, 0.46, 0]); // tail
  }
  const g = new BufferGeometry(); g.setAttribute('position', new BufferAttribute(new Float32Array(p), 3)); g.setAttribute('w', new BufferAttribute(new Float32Array(w), 1)); g.setAttribute('uv', new BufferAttribute(new Float32Array(uv), 2)); g.computeVertexNormals(); return g;
}
const sheet = (lines, tone) => paint(512, 512, (g, W, H) => { // a printed form
  g.fillStyle = tone; g.fillRect(0, 0, W, H); for (let i = 0; i < 9000; i++) { g.fillStyle = `rgba(90,60,90,${rnd() * 0.05})`; g.fillRect(rnd() * W, rnd() * H, 1 + rnd() * 3, 1); }
  g.fillStyle = lines; g.fillRect(56, 48, 250, 26); g.globalAlpha = 0.75; for (let y = 120; y < 470; y += 44) { g.fillRect(56, y, 26, 26); g.fillRect(104, y + 9, 180 + rnd() * 170, 8); } g.globalAlpha = 1;
});

export function build({ scene, camera, gl, key, redraw }) {
  scene.children.filter((o) => o.material?.type === 'ShadowMaterial').forEach((o) => { o.visible = false; });
  scene.environmentIntensity = 0.3; key.color.set('#ffdcae'); key.intensity = 4.4; key.position.set(-8, 11, 9); key.shadow.mapSize.set(2048, 2048); key.shadow.normalBias = 0.04; key.shadow.radius = 4; Object.assign(key.shadow.camera, { left: -13, right: 13, top: 11, bottom: -7, near: 1, far: 45 });
  scene.children.filter((o) => o.isHemisphereLight).forEach((o) => { o.color.set('#cfc6ff'); o.groundColor.set('#8fae5d'); o.intensity = 0.75; });
  const time = { value: 0 }; const m = new Matrix4(); const q = new Quaternion(); const v = new Vector3(); const s = new Vector3(); const e = new Euler(); const c = new Color();

  const sky = new Mesh(new SphereGeometry(70, 32, 24), new ShaderMaterial({ side: BackSide, depthWrite: false, vertexShader: 'varying vec3 d; void main(){ d=position; gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.); }',
    fragmentShader: `varying vec3 d; void main(){ float h=normalize(d).y; vec3 c=mix(vec3(1.9,1.05,.62),vec3(1.75,.72,.92),smoothstep(-.02,.09,h)); c=mix(c,vec3(.95,.62,1.45),smoothstep(.06,.20,h)); c=mix(c,vec3(.36,.66,1.75),smoothstep(.15,.40,h)); gl_FragColor=vec4(c,1.);
      #include <tonemapping_fragment>
      #include <colorspace_fragment>
    }` })); scene.add(sky);
  // sun disc cut from paper, with rings
  const sun = new Sprite(new SpriteMaterial({ transparent: true, depthWrite: false, map: paint(512, 512, (g) => { for (const [r, a] of [[250, '#ffd9b826'], [205, '#ffe0bd40'], [160, '#ffe6c066'], [118, '#fff1cf']]) { g.fillStyle = a; g.beginPath(); g.arc(256, 256, r, 0, 7); g.fill(); } }) })); sun.scale.setScalar(13); sun.position.set(8.5, 6.4, -34); scene.add(sun);

  // paper cut clouds
  const cloudMap = [0, 1, 2].map(() => paint(512, 256, (g, W, H) => { const blob = Array.from({ length: 6 }, (_, i) => [90 + i * 66, 170 - Math.sin((i + 0.5) / 6 * 3.14) * 70 * (0.6 + rnd() * 0.6), 44 + rnd() * 26]); for (const [dy, col, sh] of [[0, '#f7d7e6', 10], [16, '#ffffff', 12]]) { g.save(); g.shadowColor = 'rgba(120,70,120,.35)'; g.shadowBlur = sh; g.shadowOffsetY = 5; g.fillStyle = col; g.beginPath(); for (const [x, y, r] of blob) { g.moveTo(x + r, y + dy); g.arc(x, y + dy, r - dy * 0.5, 0, 7); } g.rect(70, 170 + dy * 0.4, 370, 36); g.fill(); g.restore(); } for (let i = 0; i < 900; i++) { g.fillStyle = 'rgba(150,100,150,.05)'; g.fillRect(rnd() * W, rnd() * H, 6, 1); } }));
  const clouds = Array.from({ length: 9 }, (_, i) => { const o = new Sprite(new SpriteMaterial({ map: cloudMap[i % 3], transparent: true, depthWrite: false })); const k = 4 + rnd() * 5; o.scale.set(k, k / 2, 1); o.position.set((rnd() - 0.5) * 50, 4.6 + (i % 5) * 1.7 + rnd(), -20 - rnd() * 10); o.userData.v = 0.0035 + rnd() * 0.005; scene.add(o); return o; });

  // folded paper hills
  const nz = noise(128, 5, 4); const N = (x, z) => nz[((Math.floor(z * 5.3 + 640) & 127) * 128) + (Math.floor(x * 5.3 + 640) & 127)];
  const ground = (x, z) => 0.35 + 0.75 * Math.sin(x * 0.27 + 0.6) * Math.cos(z * 0.23) + (N(x * 0.6, z * 0.6) - 0.5) * 0.9 - Math.max(0, z - 2) * 0.16 - Math.exp(-(x * x) / 30 - ((z - 3) ** 2) / 14) * 0.35;
  const fibre = paint(512, 512, (g, W, H) => { g.fillStyle = '#fff'; g.fillRect(0, 0, W, H); for (let i = 0; i < 16000; i++) { g.fillStyle = `rgba(60,80,40,${rnd() * 0.16})`; g.fillRect(rnd() * W, rnd() * H, 2 + rnd() * 6, 1); } g.strokeStyle = 'rgba(70,100,70,.30)'; g.lineWidth = 2; for (let y = 16; y < H; y += 32) { g.beginPath(); g.moveTo(0, y); g.lineTo(W, y); g.stroke(); } }, { repeat: [6, 5] });
  const hill = (z, lift, amp, near, far, w = 60) => { const g = new PlaneGeometry(w, 9, 46, 7).rotateX(-Math.PI / 2); const p = g.attributes.position; for (let i = 0; i < p.count; i++) { const x = p.getX(i) + (rnd() - 0.5) * 0.7; const zz = p.getZ(i) + (rnd() - 0.5) * 0.7; p.setXYZ(i, x, lift + (Math.sin(x * 0.21 + z) * 0.6 + Math.sin(x * 0.53 + z * 2) * 0.3 + rnd() * 0.22) * amp - Math.max(0, zz) * 0.32, zz); } const h = g.toNonIndexed(); h.computeVertexNormals(); const col = new Float32Array(h.attributes.position.count * 3); const A = new Color(near); const B = new Color(far); for (let i = 0; i < col.length / 9; i++) { c.lerpColors(A, B, rnd()); for (let k = 0; k < 3; k++) c.toArray(col, i * 9 + k * 3); } h.setAttribute('color', new BufferAttribute(col, 3)); const o = new Mesh(h, new MeshStandardMaterial({ vertexColors: true, roughness: 0.95, map: fibre })); o.position.z = z; o.receiveShadow = true; scene.add(o); return o; };
  hill(-24, 1.9, 1.6, '#8492dc', '#a884d0'); hill(-17, 1.35, 1.25, '#5fb3b8', '#6d95cf'); hill(-10.5, 0.8, 0.9, '#62bf78', '#3f9f82');
  const lawnGeo = (() => { const g = new PlaneGeometry(40, 17, 60, 28).rotateX(-Math.PI / 2); const p = g.attributes.position; for (let i = 0; i < p.count; i++) { const x = p.getX(i); const z = p.getZ(i); p.setY(i, ground(x, z)); } const h = g.toNonIndexed(); h.computeVertexNormals(); const col = new Float32Array(h.attributes.position.count * 3); const A = new Color('#74bf45'); const B = new Color('#3c9a4a'); for (let i = 0; i < col.length / 9; i++) { c.lerpColors(A, B, rnd()); for (let k = 0; k < 3; k++) c.toArray(col, i * 9 + k * 3); } h.setAttribute('color', new BufferAttribute(col, 3)); return h; })();
  const lawn = new Mesh(lawnGeo, new MeshStandardMaterial({ vertexColors: true, roughness: 0.95, map: fibre })); lawn.receiveShadow = true; scene.add(lawn);

  // paper grass and tulips
  const sway = (mat, k) => { mat.onBeforeCompile = (sh) => { sh.uniforms.t = time; sh.vertexShader = sh.vertexShader.replace('#include <common>', '#include <common>\nuniform float t;').replace('#include <begin_vertex>', `#include <begin_vertex>\n{ float a=instanceMatrix[3].x*.7+instanceMatrix[3].z*.5; transformed.x+=sin(t*1.6+a)*${k}*position.y; transformed.z+=cos(t*1.1+a*1.7)*${k}*.6*position.y; }`); }; return mat; };
  const blade = new BufferGeometry(); blade.setAttribute('position', new BufferAttribute(new Float32Array([-0.035, 0, 0, 0.035, 0, 0, 0.012, 0.42, 0.05, 0.03, 0, 0.02, 0.09, 0, 0, 0.13, 0.3, -0.02]), 3)); blade.computeVertexNormals();
  const grass = new InstancedMesh(blade, sway(new MeshStandardMaterial({ side: DoubleSide, roughness: 0.9 }), '.28'), 3600);
  for (let i = 0; i < 3600; i++) { const x = (rnd() - 0.5) * 30; const z = -5 + rnd() * 12.5; q.setFromEuler(e.set(0, rnd() * 6, 0)); const k = 0.5 + rnd() * 0.75; grass.setMatrixAt(i, m.compose(v.set(x, ground(x, z) - 0.03, z), q, s.set(k, k, k))); grass.setColorAt(i, c.set(['#3f8f4f', '#79c25d', '#a9d96c', '#2f7a50'][i % 4])); } grass.receiveShadow = true; scene.add(grass);
  const tulipGeo = mergeGeometries([[0, 0], [2.1, 0.02], [4.2, 0.01]].map(([a, d]) => { const g = new BufferGeometry(); g.setAttribute('position', new BufferAttribute(new Float32Array([0, 0.42, 0, -0.09, 0.56 + d, 0.05, 0, 0.7, 0.03, 0, 0.42, 0, 0, 0.7, 0.03, 0.09, 0.56 + d, 0.05]), 3)); g.computeVertexNormals(); return g.rotateY(a); }));
  const tulips = new InstancedMesh(tulipGeo, sway(new MeshStandardMaterial({ side: DoubleSide, roughness: 0.8 }), '.14'), 420); const stems = new InstancedMesh(new CylinderGeometry(0.01, 0.014, 0.44, 4).translate(0, 0.22, 0), sway(new MeshStandardMaterial({ color: '#3f8f4f' }), '.14'), 420);
  for (let i = 0; i < 420; i++) { const b = i % 6; const x = [-9, -6.4, -3.6, 4.4, 7.2, 10][b] + (rnd() - 0.5) * 3; const z = [3, 4.6, 1.6, 4.4, 2.2, 4][b] + (rnd() - 0.5) * 2.4; q.setFromEuler(e.set((rnd() - 0.5) * 0.3, rnd() * 6, (rnd() - 0.5) * 0.3)); const k = 0.75 + rnd() * 0.6; m.compose(v.set(x, ground(x, z) - 0.02, z), q, s.set(k, k, k)); tulips.setMatrixAt(i, m); stems.setMatrixAt(i, m); tulips.setColorAt(i, c.set([INK[1], '#ffd166', INK[0], '#ff8fab', '#fff6ee', INK[2]][(b + (i % 5 === 0 ? 1 : 0)) % 6])); } tulips.castShadow = true; scene.add(tulips, stems);

  // two blossom trees, canopy made of folded petals
  const petal = new BufferGeometry(); petal.setAttribute('position', new BufferAttribute(new Float32Array([0, 0, 0, 0.09, 0.03, 0.05, 0.17, 0, 0, 0, 0, 0, 0.17, 0, 0, 0.09, 0.03, -0.05]), 3)); petal.computeVertexNormals();
  const bark = new MeshStandardMaterial({ color: '#6d4a55', roughness: 0.95, map: fibre }); const crowns = [];
  const limb = (a, b, r0, r1) => { const d = b.clone().sub(a); const o = new Mesh(new CylinderGeometry(r1, r0, d.length(), 7), bark); o.position.copy(a).addScaledVector(d, 0.5); o.quaternion.setFromUnitVectors(new Vector3(0, 1, 0), d.normalize()); o.castShadow = true; scene.add(o); };
  for (const [x, z, h, dir] of [[-8.6, 0.4, 3.5, 1], [9.4, -0.6, 4.1, -1]]) { const y = ground(x, z) - 0.1; const a = new Vector3(x, y, z); const b = new Vector3(x + dir * 0.4, y + h * 0.5, z); limb(a, b, 0.2, 0.13); for (let i = 0; i < 6; i++) { const t = new Vector3(x + dir * 0.7 + Math.cos(i * 1.1) * 1.5, y + h * (0.72 + (i % 3) * 0.13), z + Math.sin(i * 1.1) * 1.0); limb(b, t, 0.09, 0.035); crowns.push([t, 0.95 + rnd() * 0.45]); } crowns.push([new Vector3(x + dir * 0.7, y + h * 1.12, z), 1.25]); }
  const blossom = new InstancedMesh(petal, sway(new MeshStandardMaterial({ side: DoubleSide, roughness: 0.85 }), '.0'), 5200);
  for (let i = 0; i < 5200; i++) { const [o, r] = crowns[i % crowns.length]; const a = rnd() * 6.283; const b = Math.acos(2 * rnd() - 1); const k = r * (0.72 + rnd() * 0.36); q.setFromEuler(e.set(rnd() * 6, rnd() * 6, rnd() * 6)); const z = 0.85 + rnd() * 0.8; m.compose(v.set(o.x + Math.sin(b) * Math.cos(a) * k * 1.15, o.y + Math.cos(b) * k * 0.72, o.z + Math.sin(b) * Math.sin(a) * k), q, s.set(z, z, z)); blossom.setMatrixAt(i, m); blossom.setColorAt(i, c.set(['#ffd3e2', '#ff9fc0', '#fff1f5', '#f47ba6', '#d9578f'][(i * 7) % 5])); } blossom.castShadow = blossom.receiveShadow = true; scene.add(blossom);
  // petals on the wind
  const NP = 260; const wind = new InstancedMesh(petal, new MeshStandardMaterial({ side: DoubleSide, roughness: 0.8, emissive: '#ff9fc0', emissiveIntensity: 0.12 }), NP); const wp = Array.from({ length: NP }, (_, i) => { wind.setColorAt(i, c.set(['#ffe3ec', '#ff9fc0', '#ffffff', '#f47ba6'][i % 4])); return { x: (rnd() - 0.5) * 26, y: rnd() * 9, z: -4 + rnd() * 12, a: rnd() * 6, v: 0.6 + rnd() }; }); wind.frustumCulled = false; scene.add(wind);

  // the pile of forms in the middle of the lawn
  const paperMat = new MeshStandardMaterial({ map: sheet('#903d8b', '#fffaf2'), roughness: 0.85, side: DoubleSide }); const PX = 0.6; const PZ = 3.1; const PY = ground(PX, PZ);
  const pile = new InstancedMesh(new PlaneGeometry(1.05, 1.4).rotateX(-Math.PI / 2), paperMat, 34); for (let i = 0; i < 34; i++) { q.setFromEuler(e.set((rnd() - 0.5) * 0.05, (rnd() - 0.5) * 0.7, (rnd() - 0.5) * 0.05)); pile.setMatrixAt(i, m.compose(v.set(PX + (rnd() - 0.5) * 0.2, PY + 0.12 + i * 0.018, PZ + (rnd() - 0.5) * 0.2), q, s.set(1, 1, 1))); } pile.castShadow = pile.receiveShadow = true; scene.add(pile);

  const flap = (mat) => { mat.onBeforeCompile = (sh) => { sh.uniforms.t = time; sh.vertexShader = sh.vertexShader.replace('#include <common>', '#include <common>\nuniform float t; attribute float w; attribute vec2 beat;').replace('#include <begin_vertex>', '#include <begin_vertex>\n{ float f=sin(t*beat.x+beat.y); float a=abs(w); transformed.y+=a*(f*.62+.12)+a*a*sin(t*beat.x+beat.y-.9)*.34; transformed.z*=1.-.16*abs(f); }'); }; return mat; };
  const craneGeo = crane(); const beats = (g, n, slow) => { const o = g.clone(); o.setAttribute('beat', new InstancedBufferAttribute(Float32Array.from({ length: n * 2 }, (_, i) => (i % 2 ? rnd() * 6.28 : slow + rnd() * slow * 0.5)), 2)); return o; };
  const NF = 112; const flock = new InstancedMesh(beats(craneGeo, NF, 6.5), flap(new MeshStandardMaterial({ side: DoubleSide, flatShading: true, roughness: 0.78, emissive: '#fff', emissiveIntensity: 0.08 })), NF); flock.castShadow = true; flock.frustumCulled = false; scene.add(flock);
  // targets that draw a form: frame, heading, check boxes and lines
  const mark = []; const row = (x0, y0, x1, y1, n) => { for (let i = 0; i < n; i++) mark.push([x0 + ((x1 - x0) * i) / Math.max(1, n - 1), y0 + ((y1 - y0) * i) / Math.max(1, n - 1)]); };
  row(-1.5, 2, 1.5, 2, 12); row(1.5, 2, 1.5, -2, 16); row(1.5, -2, -1.5, -2, 12); row(-1.5, -2, -1.5, 2, 16); row(-1.1, 1.4, 0.35, 1.4, 8); for (let i = 0; i < 4; i++) { const y = 0.7 - i * 0.62; row(-1.15, y, -0.95, y, 2); row(-0.5, y, 0.6 + (i % 2) * 0.5, y, 8); }
  const birds = Array.from({ length: NF }, (_, i) => { flock.setColorAt(i, c.set(i < 56 ? '#8a2c86' : ['#ffffff', '#fff3d6', '#ffffff', '#ffe08a'][i % 4])); const k = mark[i % mark.length]; return { x: (rnd() - 0.5) * 16, y: 3 + rnd() * 5, z: -4 + rnd() * 5, vx: 0, vy: 0, a: rnd() * 6.28, r: 3 + rnd() * 6.5, h: 3.3 + rnd() * 3.6, w: 0.16 + rnd() * 0.12, m: k, size: 0.17 + rnd() * 0.07, yaw: 0 }; });

  // forms of the workspace
  const hot = INK.map((col, i) => {
    const o = new Group(); o.userData = { i, k: 1, up: 0, grow: 0 }; const g = craneGeo.clone(); g.setAttribute('beat', new BufferAttribute(new Float32Array(craneGeo.attributes.w.count * 2).map((_, j) => (j % 2 ? i * 1.3 : 2.1 + (i % 3) * 0.3)), 2));
    const body = new Mesh(g, flap(new MeshStandardMaterial({ map: sheet('#ffffff', col), side: DoubleSide, flatShading: true, roughness: 0.72, emissive: col, emissiveIntensity: 0.1 }))); body.castShadow = true; const zone = new Mesh(new SphereGeometry(0.8, 10, 8), new MeshBasicMaterial({ transparent: true, opacity: 0, depthWrite: false })); zone.userData = { i }; scene.add(zone); o.add(body); o.userData.body = body; o.userData.zone = zone; o.visible = zone.visible = false; scene.add(o); return o;
  });
  // sheets that rise from the pile and fold into cranes
  const NR = 7; const rise = Array.from({ length: NR }, (_, i) => { const o = new Group(); const page = new Mesh(new PlaneGeometry(1.05, 1.4, 6, 8), paperMat); page.castShadow = true; const g = craneGeo.clone(); g.setAttribute('beat', new BufferAttribute(new Float32Array(craneGeo.attributes.w.count * 2).map((_, j) => (j % 2 ? i : 6)), 2)); const bird = new Mesh(g, flap(new MeshStandardMaterial({ map: paperMat.map, side: DoubleSide, flatShading: true, roughness: 0.8 }))); bird.castShadow = true; o.add(page, bird); o.userData = { page, bird, a: i / NR }; scene.add(o); return o; });

  const SPOT = [[-1.7, 2.35, 2.2], [2.9, 2.5, 1.4], [-4.3, 2.75, 0.8], [5.3, 2.15, 1.6], [0.9, 3.15, -0.8], [-6.7, 1.95, 2.0], [7.9, 6.3, -1.4], [-8.2, 6.4, -1.2]]; let seen = 0;
  // the words stand top centre: nothing that flies may cross them (0 inside the text block, 1 outside)
  const size = new Vector2(); const block = { x: 0, y: 1 }; const flat = new Vector3();
  const free = (x, y, z) => { if (block.y >= 1) return 1; flat.set(x, y, z).project(camera); return clamp(Math.max((Math.abs(flat.x) - block.x) / 0.07, (block.y - flat.y) / 0.09), 0, 1); };
  return {
    eye: [0, 2.5, 14.5], look: [0, 3.7, 0], fov: 34, aspect: 1.5, sway: 0.9, hot: hot.map((o) => o.userData.zone), // the hover area stays still while the crane drifts, so the caption does not flicker off
    /** { rows: [{ value, bad }] } at most 8, biggest first */
    setData(d) { const rows = d?.rows || []; const top = Math.max(1, ...rows.map((r) => r.value)); hot.forEach((o, i) => { o.visible = o.userData.zone.visible = !!rows[i]; if (rows[i]) o.userData.k = 0.62 + 0.72 * Math.sqrt(rows[i].value / top); }); redraw(); },
    update(t, dt, { open, live, mouse }) {
      if (camera.aspect !== seen) { seen = camera.aspect; const near = seen < 1.35; SPOT.forEach((p, i) => { hot[i].userData.p = near ? [p[0] * 0.52, p[1] + (i % 2) * 0.35, p[2]] : p; }); }
      gl.getSize(size); block.x = 460 / (size.x / 2); block.y = size.x < 760 ? 1 : 1 - (2 * (150 + Math.min(172, Math.max(110, innerWidth * 0.12)) * 0.72)) / size.y;
      time.value = t; const mx = mouse.x * 7.5; const my = 3.7 + mouse.y * 4;
      clouds.forEach((o) => { o.position.x += o.userData.v * dt; if (o.position.x > 28) o.position.x = -28; });
      const turn = (t % 26) / 26; const form = clamp(Math.min((turn - 0.3) * 6, (0.78 - turn) * 6), 0, 1); const fx = seen < 1.35 ? 0 : 8.3;
      birds.forEach((b, i) => {
        b.a += b.w * 0.016 * dt; let tx = Math.cos(b.a) * b.r * 1.25; let ty = b.h + Math.sin(b.a * 2.3) * 0.5; if (seen >= 1.35) ty += (2.9 + (b.h - 3.3) * 0.4 - ty) * clamp((8.2 - Math.abs(tx)) / 1.8, 0, 1); /* fly under the words */ let tz = -2.5 + Math.sin(b.a) * 3.2;
        if (form > 0 && i < mark.length) { const a = Math.sin(t * 0.4) * 0.25; tx += (fx + b.m[0] * Math.cos(a) - tx) * form; ty += (6.5 + b.m[1] + Math.sin(t * 1.3 + b.m[0]) * 0.06 - ty) * form; tz += (-2 + b.m[0] * Math.sin(a) - tz) * form; }
        if (live) { const dx = b.x - mx; const dy = b.y - my; const d = Math.hypot(dx, dy); if (d < 1.7) { const k = (1.7 - d) * 1.1 / (d + 0.1); tx = b.x + dx * k; ty = b.y + dy * k; } }
        const px = b.x; b.x += (tx - b.x) * 0.045 * dt; b.y += (ty - b.y) * 0.045 * dt; b.z += (tz - b.z) * 0.045 * dt; const dir = (b.x - px) / Math.max(0.2, dt); const yaw = form > 0.6 ? 0.35 : (dir >= 0 ? 0.3 : Math.PI - 0.3); b.yaw += (yaw - b.yaw) * 0.08 * dt;
        q.setFromEuler(e.set(0, b.yaw, clamp(dir * 1.2, -0.3, 0.3))); const k = b.size * (1 + form * 0.1) * free(b.x, b.y, b.z) + 0.0001; flock.setMatrixAt(i, m.compose(v.set(b.x, b.y, b.z), q, s.set(k, k, k)));
      }); flock.instanceMatrix.needsUpdate = true;
      hot.forEach((o, i) => { if (!o.visible) return; const u = o.userData; u.up += ((open === i ? 1 : 0) - u.up) * 0.14 * dt; if (u.grow < 1) u.grow = Math.min(1, u.grow + 0.016 * dt); const g = 1 - Math.pow(1 - u.grow, 3); const [x, y, z] = u.p; const a = t * (0.42 + (i % 3) * 0.06) + i * 1.7; o.position.set(x + Math.cos(a) * 0.35 - (1 - g) * 6, y + Math.sin(a * 1.4) * 0.22 + (1 - g) * 2, z + u.up * 0.8); o.rotation.set(Math.sin(a) * 0.12, (i % 2 ? Math.PI - 0.45 : -0.45) + Math.sin(a * 0.7) * 0.2 + (live ? mouse.x * 0.2 : 0), Math.cos(a) * 0.1); o.scale.setScalar(u.k * (0.4 + g * 0.6) * (1 + u.up * 0.3)); u.zone.position.set(x, y + 0.12 * u.k, z); u.zone.scale.setScalar(u.k); u.body.material.emissiveIntensity = 0.1 + u.up * 0.45; });
      rise.forEach((o, i) => { const u = o.userData; const p = (t * 0.075 + u.a) % 1; const fold = clamp((p - 0.36) * 9, 0, 1); const y = PY + 0.5 + p * p * 7.5; o.position.set(PX + Math.sin(p * 5 + i) * p * 1.4 - p * p * 5.5 * (i % 2 ? 1 : -1), y, PZ - p * 4.5); const far = clamp((1 - p) * 6, 0, 1) * free(o.position.x, y + 0.5, o.position.z); u.page.visible = fold < 1; u.bird.visible = fold > 0; u.page.scale.set((1 - fold) * 0.8 + 0.01, (1 - fold) * 0.8 + 0.01, 1); u.bird.scale.setScalar((0.1 + fold * 0.34) * far + 0.001); o.rotation.set(-1.45 * (1 - clamp(p * 4, 0, 1)) + Math.sin(t * 2 + i) * 0.25 * (1 - fold), (i % 2 ? Math.PI : 0) * fold + p * 3 * (1 - fold), Math.sin(t * 1.5 + i) * 0.2 * (1 - fold)); });
      wp.forEach((o, i) => { o.x += (0.018 + Math.sin(t * 0.7 + o.a) * 0.008) * o.v * dt; o.y -= 0.0095 * o.v * dt; if (live) { const dx = o.x - mx; const dy = o.y - my; const d = dx * dx + dy * dy; if (d < 1.6) { o.x += dx * 0.03 * dt; o.y += dy * 0.03 * dt; } } if (o.y < -0.6) { o.y = 9; o.x = (rnd() - 0.6) * 28; } if (o.x > 14) o.x = -14; q.setFromEuler(e.set(t * o.v + o.a, t * 0.8 * o.v, o.a)); const k = 0.75 * free(o.x, o.y, o.z) + 0.0001; wind.setMatrixAt(i, m.compose(v.set(o.x, o.y, o.z), q, s.set(k, k, k))); }); wind.instanceMatrix.needsUpdate = true;
      redraw();
    },
  };
}
