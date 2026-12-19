// 게임용: 병사가 쓰러질 때 바닥에 낮게 퍼지는 흙먼지 한 줌 (피·번쩍임 없음)
import { Particles, P, Rng, fit } from "../../core/index.js";
import { DUST } from "./_tone.js";
export const meta = { name: "PJ1 fx fall dust", desc: "A low dust puff spreading sideways where a soldier falls.", tags: ["pj1", "death", "dust", "one-shot"],
  size: [64, 32], origin: [32, 28], duration: 0.9, loop: false, fps: 20, bg: "ground", options: { palette: DUST, seed: 5 } };
export function create(o) {
  const C = fit(o.palette, 7), R = new Rng(o.seed), ps = new Particles({ rng: R, ground: () => 0 });
  for (let i = 0; i < 4; i++) {
    const d = i % 2 ? 1 : -1;
    ps.spawn(P.DUST, d * R.range(1, 5), -1, d * R.range(12, 26), R.range(-6, -1), R.range(0.5, 0.8), C[3 + R.int(0, 2)], R.range(2, 3.5), R.range(0, 0.08));
  }
  return { update(dt) { ps.update(dt); }, draw(p) { ps.draw(p); } };
}
