// 게임용 그림 묶음: 칼 베기 궤적만 (사람 없이). 공격한 유닛 자리에서 맞은 쪽을 보고 그린다.
import * as base from "./sword.js";
export const meta = { ...base.meta, name: "PJ1 fx sword", fps: 20, actor: undefined };
export const create = base.create;
