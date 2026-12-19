// 창 찌르기 (절제판): 기본 thrust 의 동작(창으로)만 쓰고, 별빛 번쩍임 대신 창끝 뒤로 옅은 쇳빛 선 하나와 둔탁한 타격.
import * as base from "../melee/thrust.js";
import * as thud from "./thud.js";
import { chain, fit, clamp } from "../../core/index.js";
import { STEEL, soft, noGhost } from "./_tone.js";
const OUT = 0.07, TIP = 66;
const spear = (k) => ({ ...k[1], weapon: "spear", two: true });
export const meta = { ...base.meta, name: "PJ1 spear thrust", duration: 1.1, tags: ["pj1", "spear", "thrust", "melee", "one-shot"], options: { palette: STEEL, seed: 4 } };
export const act = { ...base.act, poses: noGhost(base.act.poses.map((k) => [k[0], spear(k), ...k.slice(2)])), hits: soft(base.act.hits), dust: base.act.dust.map((d) => ({ ...d, n: 3 })) };
// 찌르는 순간 창끝 뒤로 짧게 남는 선 (0.15초)
export const streak = {
  meta: { ...meta, duration: 0.2 },
  create(o) {
    const C = fit(STEEL, 7); let t = 0;
    return {
      update(dt) { t += dt; },
      draw(p) {
        const k = clamp(1 - t / 0.18); if (k <= 0) return;
        const head = TIP * clamp(t / OUT), tail = head - 26 * k;
        p.line(tail, -26, head, -26, (u) => C[3 + Math.round(u * 2)], (u) => k * (0.3 + 0.7 * u));
        p.line(tail + 8, -24, head - 4, -24, C[3], k * 0.4);
      },
    };
  },
};
export const create = chain([{ fx: streak, t: 0 }, { fx: thud, t: OUT, x: TIP + 6, height: 26, power: 0.8 }]);
