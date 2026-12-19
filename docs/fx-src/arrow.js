// 활 쏘기 (절제판): 기본 arrow-shot 의 동작·화살에, 맞는 곳은 번쩍임 대신 둔탁한 타격.
import * as base from "../moves/arrow-shot.js";
import * as arrow from "../projectiles/arrow.js";
import * as thud from "./thud.js";
import { chain } from "../../core/index.js";
import { soft } from "./_tone.js";
const LOOSE = 0.56, FLY = 0.24, HIT = LOOSE + FLY, TX = 180, SPEED = (TX - 30) / FLY;
export const meta = { ...base.meta, name: "PJ1 arrow shot", tags: ["pj1", ...base.meta.tags] };
export const act = { ...base.act, hits: soft(base.act.hits) };
export const create = chain([
  { fx: arrow, t: LOOSE, until: HIT, x: (t) => 30 + (t - LOOSE) * SPEED, y: -28, light: 0.2 },
  { fx: thud, t: HIT, x: TX - 10, height: 28, power: 0.8 },
]);
