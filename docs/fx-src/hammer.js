// 망치 내려치기 (절제판): 기본 hammer-smash 의 동작만 쓰고, 흰 돔·빛 대신 흙먼지가 발밑에 퍼지는 둔탁한 타격.
import * as base from "../melee/hammer-smash.js";
import * as thud from "./thud.js";
import { chain } from "../../core/index.js";
import { soft, noGhost } from "./_tone.js";
const HIT = 0.15;
export const meta = { ...base.meta, name: "PJ1 hammer blow", duration: 1.4, tags: ["pj1", "hammer", "melee", "one-shot"], options: { seed: 9 } };
export const act = { ...base.act, poses: noGhost(base.act.poses), hits: soft(base.act.hits, 0.6).map((h) => ({ ...h, stop: 0.09 })), dust: base.act.dust.map((d) => ({ ...d, n: 4 })) };
export const create = chain([{ fx: thud, t: HIT, x: 30, height: 4, power: 1.8, gore: 0 }]);
