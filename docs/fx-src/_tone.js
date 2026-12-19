// PJ1 (삼국지 시대 냉병기 전투) 공용 색: 마법 없음, 번쩍임·빛 최소, 쇠·흙·피 빛만.
export const STEEL = ["#1e232b", "#343b46", "#525a66", "#7a828c", "#a7adb3", "#cfd2d4", "#e9e9e6"];
export const SPARKS = ["#f4e6c0", "#d8b878", "#a07848", "#5e4630"];
export const DUST = ["#2a2218", "#463a2a", "#6a5a42", "#8e7a5c", "#b09c7c", "#cdbd9e", "#e4d8bf"];
export const BLOOD = ["#2a0a0c", "#4e1014", "#74181a", "#962620"];
// 맞는 순간 멈춤은 짧게, 흔들림은 작게
export const soft = (hits, k = 0.4) => hits.map((h) => ({ ...h, stop: Math.min(h.stop, 0.06), shake: h.shake * k, amp: 1, push: h.push * 0.6, straw: h.straw * 0.6, flash: 0, skin: null }));
// 잔상(ghost) 빼기: 휘두를 때 남는 푸른 그림자 없음
export const noGhost = (poses) => poses.map(([t, q, ...r]) => { const { ghost, ...rest } = q; return [t, rest, ...r]; });
