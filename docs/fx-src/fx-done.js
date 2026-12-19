// 게임용: 건물이 다 지어졌을 때 바닥을 따라 둥글게 밀려나는 먼지 + 위로 튀는 나무 부스러기 몇 개 (번쩍임 없음)
import { Particles, P, Rng, fit } from "../../core/index.js";
import { DUST } from "./_tone.js";
export const meta = { name: "PJ1 fx build done", desc: "A low dust ring pushed out along the ground and a few wood bits as a building is finished.", tags: ["pj1", "build", "dust", "one-shot"],
  size: [128, 64], origin: [64, 50], duration: 1.3, loop: false, fps: 20, bg: "ground", options: { palette: DUST, seed: 9 } };
export function create(o) {
  const C = fit(o.palette, 7), R = new Rng(o.seed), ps = new Particles({ rng: R, ground: () => 0 });
  for (let i = 0; i < 10; i++) {
    const a = (i / 10) * Math.PI * 2 + R.range(-0.2, 0.2), s = R.range(28, 44);
    ps.spawn(P.DUST, Math.cos(a) * 10, Math.sin(a) * 3 - 2, Math.cos(a) * s, Math.sin(a) * s * 0.3 - 3, R.range(0.7, 1.1), C[3 + R.int(0, 2)], R.range(3, 5.5), R.range(0, 0.06));
  }
  for (let i = 0; i < 4; i++)
    ps.spawn(P.GRIT, R.range(-10, 10), -8, R.range(-35, 35), R.range(-90, -55), R.range(0.6, 0.9), [0x6a421e, 0x8e5c2c, 0xb47c40, 0x8e5c2c][i]);
  return { update(dt) { ps.update(dt); }, draw(p) { ps.draw(p); } };
}
