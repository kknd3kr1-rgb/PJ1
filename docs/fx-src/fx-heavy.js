// 게임용: 망치·기병 돌격에 맞은 자리 (발밑까지 퍼지는 흙먼지, 핏방울 적게)
import * as thud from "./thud.js";
export const meta = { ...thud.meta, name: "PJ1 fx heavy", size: [128, 72], origin: [64, 62], fps: 20, duration: 1.2, options: { ...thud.meta.options, power: 1.8, gore: 0.6, height: 14, seed: 8 } };
export const create = thud.create;
