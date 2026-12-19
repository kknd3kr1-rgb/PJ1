// 게임용: 돌 캐는 조각 (회색 돌빛)
import * as chips from "./chips.js";
export const meta = { ...chips.meta, name: "PJ1 fx stone chips", options: { ...chips.meta.options, palette: ["#1c1c24", "#2c2c38", "#42424f", "#5c5c6b", "#7d7d8c", "#a4a4b2", "#d0d0da"], count: 5, seed: 6 } };
export const create = chips.create;
