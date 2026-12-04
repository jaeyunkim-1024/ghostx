import type { components } from "./api-types";

/** 관리자 서버 OpenAPI 에서 생성한 타입 (npm run gen:api) */
export type Schemas = components["schemas"];
export type AccountRow = Schemas["AccountRow"];
export type AccountDetail = Schemas["AccountDetail"];
export type CharacterRow = Schemas["CharacterRow"];
export type CharacterDetail = Schemas["CharacterDetail"];
export type ItemRow = Schemas["ItemRow"];
export type CommandView = Schemas["CommandView"];
export type CommandPage = Schemas["CommandPage"];
export type Override = Schemas["Override"];
export type Meta = Schemas["Meta"];
export type InviteRow = Schemas["InviteRow"];
export type InviteAccount = Schemas["InviteAccount"];
export type CharStatRow = Schemas["Row"];
export type HistoryRow = Schemas["Entry"];
/** #29 몬스터 드롭표 (DropTableController) */
export type DropTable = Schemas["DropTable"];
export type DropGroupView = Schemas["DropGroupView"];
export type DropItemView = Schemas["DropItemView"];
export type DropSaved = Schemas["DropSaved"];
export type Page<T> = { items: T[]; total: number; page: number; size: number };

/** 피드백 처리 상태 (028 · FeedbackController) — openapi.json 재생성 전이라 직접 적음 (관리자 서버 data class 와 같음) */
export type FeedbackRow = {
  postId: number; title: string; accountId: number; author: string; status: number; statusLabel: string;
  comments: number; createdAt: string; updatedAt?: string | null; statusUpdatedAt?: string | null; statusAdmin?: string | null;
  /** 분류 0 QA · 1 정보공유 (031 · #42) */
  category: number; categoryLabel: string;
};
export type FeedbackComment = { commentId: number; author: string; admin: boolean; body: string; createdAt: string; updatedAt?: string | null };
/** images = 첨부 그림 번호 (037 — 런처 사진 첨부 · 인게임 리포트 스크린샷), 그림 = /api/admin/feedback/images/{번호} */
export type FeedbackDetail = { post: FeedbackRow; body: string; comments: FeedbackComment[]; images: number[] };
export type FeedbackPage = Page<FeedbackRow> & { counts: Record<string, number>; categoryCounts: Record<string, number> };
/** 피드백 분류 (031 — 런처 탭 이름과 같음). 처리 상태는 QA 에만 */
export const FEEDBACK_CATEGORY = ["QA", "정보공유"] as const;
export const FEEDBACK_QA = 0;
/** 공지사항 (031 · NoticeController, #40) — openapi.json 재생성 전이라 직접 적음 */
export type NoticeRow = {
  noticeId: number; title: string; pinned: boolean; visible: boolean; adminLogin: string; updatedAdmin?: string | null;
  createdAt: string; updatedAt?: string | null;
};
export type NoticeDetail = { notice: NoticeRow; body: string };
export const NOTICE_TITLE_MAX = 100;
export const NOTICE_BODY_MAX = 8000;
/** 명예칭호 (CharacterController /titles · titles.csv) — openapi.json 재생성 전이라 직접 적음 */
export type TitleDef = { id: number; name: string; unique: boolean; ability: string; explain: string };
export type OwnedTitle = { titleId: number; name?: string | null; standby: boolean; expiresAt?: string | null; createdAt: string };
export type TitlesView = { current: number; owned: OwnedTitle[]; all: TitleDef[] };
/** 상태 번호 → 이름 · 배지 색 (런처 칩과 같은 이름) */
export const FEEDBACK_STATUS: { label: string; cls: string }[] = [
  { label: "요청", cls: "" },
  { label: "진행 중", cls: "wait" },
  { label: "처리 완료", cls: "ok" },
  { label: "거절", cls: "bad" },
];

export class ApiError extends Error {
  constructor(public status: number, public code: string, message: string) {
    super(message);
  }
}

/** 브라우저에서 /api/admin/* (Route Handler) 호출. 401 이면 Shell 이 로그인 화면으로 보냄 */
export async function api<T>(path: string, init?: { method?: string; body?: unknown }): Promise<T> {
  const res = await fetch(`/api/admin${path}`, {
    method: init?.method ?? "GET",
    headers: init?.body === undefined ? undefined : { "content-type": "application/json" },
    body: init?.body === undefined ? undefined : JSON.stringify(init.body),
    cache: "no-store",
  });
  const text = await res.text();
  const data = text ? JSON.parse(text) : undefined;
  if (!res.ok) throw new ApiError(res.status, data?.code ?? "error", data?.message ?? `요청 실패 (${res.status})`);
  return data as T;
}

export const COMMAND_STATUS = ["대기", "완료", "실패"] as const;

/** 명령 종류 → 한글 (미리보기 문제 4: SETTINGS_RELOAD · ITEM_GRANT 영어 그대로였음) */
export const COMMAND_TYPE: Record<string, string> = {
  CHAR_MOVE: "캐릭터 이동",
  CHAR_RENAME: "이름 변경",
  ITEM_GRANT: "아이템 지급",
  ACCOUNT_KICK: "접속 끊기",
  SETTINGS_RELOAD: "운영값 다시 읽기",
  CHAR_EDIT: "캐릭터 값 수정",
  ITEM_REMOVE: "아이템 회수",
  ITEM_ENHANCE: "강화 수정",
  MAIL_SEND: "우편 보상",
  CHAR_MISSION: "던전(미션) 이동",
  CHAR_DELETE: "캐릭터 삭제",
  CHAR_RESTORE: "캐릭터 복구",
  ACCOUNT_DELETE: "계정 삭제",
  ACCOUNT_RESTORE: "계정 복구",
  INVITE_CREATE: "초대 코드 발급",
  INVITE_UPDATE: "초대 코드 수정",
  FEEDBACK_STATUS: "피드백 상태 변경",
  FEEDBACK_CATEGORY: "피드백 분류 이동",
  NOTICE_CREATE: "공지 작성",
  NOTICE_UPDATE: "공지 수정",
  NOTICE_DELETE: "공지 삭제",
  TITLE_GRANT: "명예칭호 지급",
  TITLE_REMOVE: "명예칭호 회수",
  TITLE_EQUIP: "명예칭호 장착",
};

export const ACCOUNT_STATUS: Record<number, { label: string; cls: string }> = {
  0: { label: "정상", cls: "ok" },
  1: { label: "비활성", cls: "bad" },
  2: { label: "삭제", cls: "bad" },
};

export function formatDate(v?: string | null): string {
  if (!v) return "-";
  return v.replace("T", " ").slice(0, 19);
}

export function formatPlayTime(sec: number): string {
  const h = Math.floor(sec / 3600);
  const m = Math.floor((sec % 3600) / 60);
  return h > 0 ? `${h}시간 ${m}분` : `${m}분`;
}

export function n(v: number | null | undefined): string {
  return v == null ? "-" : v.toLocaleString("ko-KR");
}
