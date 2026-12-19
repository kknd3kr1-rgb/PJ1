// 게임용 그림 묶음: 창끝 뒤 옅은 선 (사람 없이). 공격한 유닛 자리에서 맞은 쪽을 보고 그린다.
import { streak } from "./spear.js";
export const meta = { ...streak.meta, name: "PJ1 fx spear", size: [112, 40], origin: [26, 34], fps: 20, actor: undefined, duration: 0.2 };
export const create = streak.create;
