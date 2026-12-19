// 칼 베기 (절제판): 기본 sword-slash 의 움직임을 쓰되 푸른빛 대신 쇳빛, 빛 약하게, 작게, 멈춤 짧게.
import * as base from "../melee/sword-slash.js";
import { STEEL, SPARKS, soft, noGhost } from "./_tone.js";
export const meta = { ...base.meta, name: "PJ1 sword cut", tags: ["pj1", ...base.meta.tags], options: { ...base.meta.options, palette: STEEL, sparks: SPARKS, radius: 34 } };
export const act = { ...base.act, poses: noGhost(base.act.poses), hits: soft(base.act.hits), dust: base.act.dust.map((d) => ({ ...d, n: 3 })) };
export const create = base.create;
