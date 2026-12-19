// 게임용: 칼·창·화살에 맞은 자리 (흙먼지 조금·핏방울 조금)
import * as thud from "./thud.js";
export const meta = { ...thud.meta, name: "PJ1 fx hit", fps: 20, options: { ...thud.meta.options, power: 0.8, gore: 1 } };
export const create = thud.create;
