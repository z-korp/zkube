import {
  Color,
  InstancedMesh,
  Object3D,
  PlaneGeometry,
  Scene,
  ShaderMaterial,
  Texture,
  Vector2,
  Vector4,
} from "three";

export type Tile = {
  row: number;
  col: number;
  width: number;
  mesh: Object3D;
  phase: number;
  lift: number;
  highlight: number;
  flash: number;
  dissolve: number;
  threat: number;
};
export function tile(row: number, col: number, width: number): Tile {
  return {
    row,
    col,
    width,
    mesh: new Object3D(),
    phase: (row * 8 + col) * 0.13,
    lift: 0,
    highlight: 0,
    flash: 0,
    dissolve: 0,
    threat: 0,
  };
}
const capacity = 110;
export function runes(
  scene: Scene,
  plane: PlaneGeometry,
  textures: Texture[],
  palette: Record<string, string>,
) {
  const time = { value: 0 };
  const key = new Color(palette["light-key"]),
    glow = new Color(palette["light-glow"]);
  const rows = () => Array.from({ length: capacity }, () => new Vector4());
  function batch(width: number) {
    const motion = rows(),
      state = rows();
    const material = new ShaderMaterial({
      transparent: true,
      depthWrite: false,
      uniforms: {
        uMap: { value: textures[width - 1] },
        uLightKey: { value: key },
        uLightGlow: { value: glow },
        uTime: time,
        uTint: { value: new Color(palette["block-tint-" + width]) },
        uSize: { value: new Vector2(width, 1) },
        motion: { value: motion },
        state: { value: state },
      },
      vertexShader: `
 uniform vec4 motion[${capacity}],state[${capacity}];
 varying vec4 vMotion,vState;
 varying vec2 vUv,vWorld;
 void main(){
 vMotion=motion[gl_InstanceID]; vState=state[gl_InstanceID];
 vec4 p=instanceMatrix*vec4(position,1.);
 vWorld=p.xy; vUv=uv;
 gl_Position=projectionMatrix*modelViewMatrix*p;
 }`,
      fragmentShader: `
 varying vec2 vUv,vWorld;
 varying vec4 vMotion,vState;
 uniform sampler2D uMap;
 uniform vec3 uLightKey,uLightGlow,uTint;
 uniform float uTime;
 uniform vec2 uSize;
 void main(){
 float uPhase=vMotion.x,uLift=vMotion.y,uHighlight=vMotion.z,uFlash=vMotion.w;
 float uDissolve=vState.x,uPreview=vState.y,uThreat=vState.z;
 vec2 bevel=vec2(0.11/uSize.x,0.11);
 vec2 d=min(vUv,1.-vUv)/bevel;
 vec2 edge=1.-smoothstep(vec2(0.),vec2(1.),d);
 vec3 n=normalize(vec3(edge*sign(vUv-.5),.65));
 float rim=1.-n.z;
 vec4 c=texture2D(uMap,vUv);
 float t=uTime<0.?0.:uTime;
 float pulse=.8+.2*sin(t*7.);
 float focus=uLift+uHighlight*pulse;
 float beam=fract(t*.2+.39-(vWorld.x+vWorld.y)*.03+uPhase*.002);
 float sheen=uTime<0.?0.:1.-smoothstep(0.,.04,abs(beam-.5));
 c.rgb*=1.+max(n.y,0.)*.16+min(n.y,0.)*.22-.23*edge.x*edge.y;
 c.rgb*=1.-.52*uThreat;
 c.rgb+=sheen*(.045+.05*focus)*uLightKey+rim*(.04*uTint+focus*mix(uLightGlow,uLightKey,vUv.y));
 c.rgb=mix(c.rgb,uLightKey,uFlash);
 c.a*=smoothstep(uDissolve-.005,uDissolve+.01,vWorld.x/8.);
 if(uPreview>1.){
 c.rgb=mix(c.rgb,uLightGlow,rim*pulse);
 c.a*=.42+rim*.7;
 }else c.a*=1.-.32*uPreview;
 gl_FragColor=c;
 #include <colorspace_fragment>
 }`,
    });
    const mesh = new InstancedMesh(plane, material, capacity);
    mesh.frustumCulled = false;
    scene.add(mesh);
    return { mesh, motion, state };
  }
  const batches = textures.map((_, i) => batch(i + 1));
  const shadows = new InstancedMesh(
    plane,
    new ShaderMaterial({
      transparent: true,
      depthWrite: false,
      vertexShader: `varying vec2 vUv; varying float lift;
 void main(){vUv=uv;lift=instanceMatrix[2][2]-1.;
 gl_Position=projectionMatrix*modelViewMatrix*instanceMatrix*vec4(position,1.);}`,
      fragmentShader: `varying vec2 vUv;varying float lift;
 void main(){vec2 d=abs(vUv-.5);gl_FragColor=vec4(0.,.01,.03,.8*(1.-smoothstep(.34-.14*lift,.5,max(d.x,d.y))));}`,
    }),
    capacity,
  );
  shadows.renderOrder = -1;
  shadows.frustumCulled = false;
  scene.add(shadows);
  const shadow = new Object3D();
  function render(tiles: Tile[], ghost: Tile, seconds: number) {
    time.value = seconds;
    for (const { mesh } of batches) mesh.count = 0;
    shadows.count = 0;
    function put(b: Tile) {
      const { mesh, motion, state } = batches[b.width - 1],
        i = mesh.count++;
      const m = b.mesh;
      m.updateMatrix();
      mesh.setMatrixAt(i, m.matrix);
      motion[i].set(b.phase, b.lift, b.highlight, b.flash);
      state[i].set(
        b.dissolve,
        b === ghost ? 2 : b.row < 0 ? 1 : 0,
        b.threat,
        0,
      );
      if (b === ghost || b.dissolve >= (b.col + b.width) / 8 || m.scale.y < 0.1)
        return;
      shadow.position.set(
        m.position.x + 0.06 * b.lift,
        m.position.y - 0.05 - 0.09 * b.lift,
        0.6,
      );
      shadow.scale.set(m.scale.x + 0.1, m.scale.y + 0.12, 1 + b.lift);
      shadow.updateMatrix();
      shadows.setMatrixAt(shadows.count++, shadow.matrix);
    }
    if (ghost.mesh.visible) put(ghost);
    tiles.forEach(put);
    for (const mesh of [shadows, ...batches.map((b) => b.mesh)]) {
      mesh.visible = mesh.count > 0;
      mesh.instanceMatrix.needsUpdate = true;
    }
  }
  return {
    render,
    dispose() {
      for (const mesh of [shadows, ...batches.map((b) => b.mesh)]) {
        mesh.dispose();
        mesh.material.dispose();
      }
    },
  };
}
