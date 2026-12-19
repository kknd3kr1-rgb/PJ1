// 부스러기 튐: 나무 베기·돌 캐기·건물 맞음. 번쩍임 없이 조각 몇 개가 튀어 떨어지고 먼지 한 줌.
import { Particles, P, Rng, fit } from "../../core/index.js";
import { DUST } from "./_tone.js";
export const meta = {
  name: "PJ1 chips", desc: "A few chips fly off and drop, with a pinch of dust.", tags: ["pj1", "chips", "one-shot"],
  size: [72, 56], origin: [36, 50], duration: 0.9, loop: false, fps: 20, bg: "ground",
  options: { palette: ["#2e1a0c", "#4a2c14", "#6a421e", "#8e5c2c", "#b47c40", "#d8a464", "#ecc890"], dust: DUST, height: 12, count: 6, seed: 3 },
};
export function create(o) {
  const C = fit(o.palette, 7), D = fit(o.dust, 7), R = new Rng(o.seed), ps = new Particles({ rng: R, ground: () => 0 });
  const y0 = -o.height;
  for (let i = 0; i < o.count; i++)
    ps.spawn(P.GRIT, R.range(-2, 2), y0 + R.range(-2, 2), R.range(-50, 50), R.range(-110, -40), R.range(0.5, 0.8), C[2 + R.int(0, 3)]);
  for (let i = 0; i < 2; i++)
    ps.spawn(P.DUST, R.range(-3, 3), y0, R.range(-15, 15), R.range(-15, -3), R.range(0.4, 0.7), D[4 + R.int(0, 1)], R.range(2, 3.5));
  let t = 0;
  return { update(dt) { t += dt; ps.update(dt); }, draw(p) { ps.draw(p); } };
}
