// 게임용: 짓는 중인 건물 둘레 먼지 (천천히 피어오르고 옅어짐) + 나무 부스러기 조금
import { Particles, P, Rng, fit } from "../../core/index.js";
import { DUST } from "./_tone.js";
export const meta = { name: "PJ1 fx build dust", desc: "Slow dust rising round a building site, a few wood bits.", tags: ["pj1", "build", "dust", "one-shot"],
  size: [96, 64], origin: [48, 58], duration: 1.6, loop: false, fps: 20, bg: "ground", options: { palette: DUST, seed: 2 } };
export function create(o) {
  const C = fit(o.palette, 7), R = new Rng(o.seed), ps = new Particles({ rng: R, ground: () => 0 });
  for (let i = 0; i < 5; i++)
    ps.spawn(P.DUST, R.range(-14, 14), R.range(-4, 0), R.range(-10, 10), R.range(-22, -8), R.range(0.8, 1.3), C[3 + R.int(0, 2)], R.range(3, 6), R.range(0, 0.3));
  for (let i = 0; i < 3; i++)
    ps.spawn(P.GRIT, R.range(-6, 6), -10, R.range(-30, 30), R.range(-80, -40), R.range(0.5, 0.8), [0x6a421e, 0x8e5c2c, 0xb47c40][i]);
  return { update(dt) { ps.update(dt); }, draw(p) { ps.draw(p); } };
}
