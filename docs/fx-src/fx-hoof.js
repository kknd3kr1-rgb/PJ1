// 게임용: 말이 달릴 때 발밑 흙먼지 한 줌 (낮게 뒤로 흩어짐)
import { Particles, P, Rng, fit } from "../../core/index.js";
import { DUST } from "./_tone.js";
export const meta = { name: "PJ1 fx hoof dust", desc: "A low puff of dust kicked back from hooves.", tags: ["pj1", "dust", "horse", "one-shot"],
  size: [64, 32], origin: [40, 28], duration: 0.8, loop: false, fps: 20, bg: "ground", options: { palette: DUST, seed: 4 } };
export function create(o) {
  const C = fit(o.palette, 7), R = new Rng(o.seed), ps = new Particles({ rng: R, ground: () => 0 });
  for (let i = 0; i < 3; i++)
    ps.spawn(P.DUST, R.range(-4, 4), -1, R.range(-30, -10), R.range(-10, -2), R.range(0.45, 0.75), C[4 + R.int(0, 1)], R.range(2, 3.5));
  return { update(dt) { ps.update(dt); }, draw(p) { ps.draw(p); } };
}
