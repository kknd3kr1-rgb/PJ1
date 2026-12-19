// 절제된 둔탁한 타격: 번쩍임 없이 흙먼지 몇 덩이·작은 흙 부스러기·핏방울 조금. 망치·화살·창 끝에 쓴다.
import { Particles, P, Rng, fit, hex } from "../../core/index.js";
import { DUST, BLOOD } from "./_tone.js";

export const meta = {
  name: "PJ1 thud",
  desc: "A muted hit: a few dust puffs, clods and a couple of dark blood drops, no flash.",
  tags: ["pj1", "impact", "hit", "dust", "one-shot"],
  size: [96, 64],
  origin: [48, 56],
  duration: 1.1,
  loop: false,
  fps: 30,
  bg: "ground",
  options: { palette: DUST, blood: BLOOD, height: 24, power: 1, gore: 1, seed: 5 },
};

export function create(o) {
  const C = fit(o.palette, 7), Bl = fit(o.blood, 4), R = new Rng(o.seed), k = o.power;
  const ps = new Particles({ rng: R, ground: () => 0 });
  const y0 = -o.height;
  // 맞은 자리의 먼지 몇 덩이 (뒤로 퍼지며 옅어짐)
  for (let i = 0; i < Math.round(5 * k); i++)
    ps.spawn(P.DUST, R.range(-3, 3), y0 + R.range(-4, 4), R.range(5, 35), R.range(-20, 5), R.range(0.4, 0.8), C[4 + R.int(0, 1)], R.range(2.5, 4.5) * Math.sqrt(k));
  // 발밑 먼지 (무게가 있으면)
  if (k > 1.2) for (let i = 0; i < 6; i++) {
    const d = R.pick([-1, 1]);
    ps.spawn(P.DUST, d * R.range(2, 10), -2, d * R.range(20, 60), R.range(-12, -2), R.range(0.6, 1), C[3 + R.int(0, 2)], R.range(3, 6));
  }
  // 흙 부스러기
  for (let i = 0; i < Math.round(4 * k); i++)
    ps.spawn(P.GRIT, R.range(-2, 2), y0 + R.range(-2, 2), R.range(10, 70), R.range(-90, -20), R.range(0.5, 0.9), C[1 + R.int(0, 1)]);
  // 핏방울 조금 (어두운 빨강, 땅에 떨어짐)
  for (let i = 0; i < Math.round(3 * o.gore); i++)
    ps.spawn(P.GRIT, R.range(-1, 2), y0 + R.range(-2, 2), R.range(20, 80), R.range(-70, -10), R.range(0.4, 0.8), Bl[1 + R.int(0, 2)]);
  let t = 0;
  return {
    update(dt) { t += dt; ps.update(dt); },
    draw(p) {
      // 맞는 순간 2프레임만 작은 흰빛이 아닌 밝은 흙빛 점
      if (t < 0.05) p.circle(0, y0, 2, C[6]);
      ps.draw(p);
    },
  };
}
