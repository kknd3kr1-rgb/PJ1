// 게임용: 건물이 무너질 때 먼지 덩이 + 낮은 연기 기둥 + 불씨 조금 (폭발 아님)
import { Particles, P, Rng, fit } from "../../core/index.js";
import { DUST } from "./_tone.js";
export const meta = { name: "PJ1 fx collapse", desc: "A building gives way: a rolling dust bank, a low smoke column, a few embers.", tags: ["pj1", "building", "smoke", "one-shot"],
  size: [160, 160], origin: [80, 150], duration: 3, loop: false, fps: 15, bg: "ground", options: { palette: DUST, seed: 7 } };
export function create(o) {
  const C = fit(o.palette, 7), R = new Rng(o.seed), ps = new Particles({ rng: R, ground: () => 0 });
  for (let i = 0; i < 12; i++) {
    const d = R.pick([-1, 1]);
    ps.spawn(P.DUST, d * R.range(0, 30), R.range(-6, 0), d * R.range(10, 50), R.range(-14, -2), R.range(1, 1.8), C[3 + R.int(0, 2)], R.range(5, 9), R.range(0, 0.2));
  }
  for (let i = 0; i < 7; i++)
    ps.spawn(P.SMOKE, R.range(-16, 16), R.range(-10, -2), R.range(-6, 6), R.range(-30, -16), R.range(1.6, 2.4), 0, R.range(6, 10), R.range(0.1, 0.8));
  for (let i = 0; i < 6; i++)
    ps.spawn(P.EMBER, R.range(-14, 14), R.range(-12, -4), R.range(-10, 10), R.range(-40, -20), R.range(0.8, 1.6), 0, 1, R.range(0, 0.6));
  return { update(dt) { ps.update(dt); }, draw(p) { ps.draw(p); } };
}
