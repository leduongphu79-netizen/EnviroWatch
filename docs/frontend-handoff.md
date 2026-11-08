# EnviroWatch — Tài liệu bàn giao cho nhóm Frontend (Vue 3 + Vite)

Ngày viết: 2026-11-08. Đối tượng: nhóm làm giao diện Vue 3 + Vite. Backend (Gateway, Identity, Environmental,
Notification, Alert, Ingestion) đã xong Phase 1–2; **chưa có frontend**.

## Cách đọc tài liệu này

Mọi route, trường, mã lỗi, giới hạn dưới đây được lấy từ **mã nguồn** (bảng route của Gateway trong
`src/Gateway/EnviroWatch.Gateway/appsettings.json`, DTO `ResponseModels.cs` / `RequestModels.cs`, `ProblemResults.cs`, `RateLimitSetup.cs`,
`CLAUDE.md`) và từ **các lần gọi thật** vào stack đang chạy ngày 2026-11-08. Nhãn:

| Nhãn | Nghĩa |
|---|---|
| **[đã kiểm]** | Đã gọi thật qua Gateway `http://localhost:5000` ngày 2026-11-08 và đối chiếu lại sau khi viết (Phụ lục B). Token, khóa, mật khẩu thật không có trong tài liệu; chỗ nào rút gọn có dấu `…`. |
| **[theo mã]** | Lấy từ mã / test / tài liệu thiết kế, **chưa** gọi thật trong lần viết này. |
| **[chưa kiểm]** | Chưa xác nhận bằng bất cứ cách nào ngoài suy luận. Nhóm Vue phải kiểm lại khi tích hợp (xem §9). |

Quy ước: ví dụ JSON được rút gọn (`…`) cho dễ đọc nhưng **không sửa giá trị**. `<access-token>` / `<refresh-token>` là chỗ giữ chỗ.

---

## 1. Tổng quan

### 1.1 Chỉ gọi Gateway

| | Giá trị |
|---|---|
| Base URL (dev) | `http://localhost:5000` |
| Tiền tố | `/api/environmental/...`, `/api/identity/...`, `/api/notifications...` |
| Không được gọi | Cổng 5001 / 5002 / 5003 (service trực tiếp). Ở dev chúng được publish ra host nên gọi được, nhưng **bỏ qua** allowlist, rate limit, CORS; production chỉ có cổng Gateway. Code Vue không bao giờ chứa URL này. |
| Đường không khai báo | `404` `not-found` (cùng một thân), **kể cả sai method** (ví dụ `PUT /api/identity/me` → 404, không phải 405) **[đã kiểm]** |
| `/health` của service | Không có qua Gateway (404) — theo thiết kế |

Gateway chỉ nhận đúng **25 route** khai báo trong allowlist (§3). Tên route trong §3 (`env-regions`, `id-login`...) là tên YARP, chỉ để đối chiếu với `appsettings.json`;
Vue không dùng.

### 1.2 CORS

Cấu hình trong `src/Gateway/EnviroWatch.Gateway/Program.cs` + `appsettings.json`:

| | |
|---|---|
| Origin được phép | **Đúng một** origin cấu hình (`GATEWAY_CORS_ORIGIN`); dev: `http://localhost:5173` (cổng mặc định của Vite). Không bao giờ `*`. Origin khác → không có `Access-Control-Allow-Origin` **[đã kiểm]** |
| Credentials | **Không.** Đừng đặt `credentials: 'include'`; không có cookie nào trong thiết kế |
| Methods | `GET, POST, PUT, PATCH, DELETE` |
| Request headers cho phép | `Authorization`, `Content-Type`, `X-Request-Id`. **Header tùy ý khác** (ví dụ `X-Requested-With`, `X-Api-Key`) làm preflight thất bại |
| Response headers đọc được từ JS | `Retry-After`, `X-Request-Id` (các header khác như `Content-Type` luôn đọc được) |
| Preflight | `OPTIONS` → `204`, `Access-Control-Max-Age: 600` (10 phút) **[đã kiểm bằng curl; chưa kiểm bằng trình duyệt thật — xem §9]** |
| `401`, `429` | Vẫn mang `Access-Control-Allow-Origin` (đã kiểm với `429`), nên JS đọc được thân lỗi |

Hệ quả cho Vue: mọi request có `Authorization` hoặc `Content-Type: application/json` đều **kích hoạt preflight** (không phải "simple request").
Preflight cũng **tính vào hạn mức flood** (§6). Khi kiểm tích hợp, gọi thẳng `http://localhost:5000` từ trang `http://localhost:5173`;
**đừng dùng proxy của Vite** trong lúc kiểm, vì proxy che mất lỗi CORS thật.

Ví dụ preflight thật cho `PUT /api/identity/me/subscriptions/hanoi` **[đã kiểm]**:

```
OPTIONS /api/identity/me/subscriptions/hanoi
Origin: http://localhost:5173
Access-Control-Request-Method: PUT
Access-Control-Request-Headers: authorization,content-type

HTTP/1.1 204 No Content
Access-Control-Allow-Headers: Authorization,Content-Type,X-Request-Id
Access-Control-Allow-Methods: GET,POST,PUT,PATCH,DELETE
Access-Control-Allow-Origin: http://localhost:5173
Access-Control-Max-Age: 600
Vary: Origin
```

### 1.3 `X-Api-Key` KHÔNG dùng từ trình duyệt

API key (route `E1–E6` chấp nhận) dành cho script / ứng dụng phía server của developer. Trình duyệt **không được** gửi `X-Api-Key`:
nó không nằm trong danh sách header CORS cho phép, và một khóa nhúng vào bundle JS là khóa công khai. Dữ liệu Environmental vốn công khai,
trình duyệt gọi **ẩn danh hoặc kèm Bearer** là đủ. Gửi cả `Authorization` lẫn `X-Api-Key` → `400 ambiguous-credentials` **[theo mã]**; `X-Api-Key` trên route khác E1–E6 →
`401 credential-not-accepted` **[đã kiểm]**. (UI quản lý API key — tạo / liệt kê / thu hồi, route R16–R17 — vẫn dùng Bearer như bình thường; màn hình đó chỉ hiện khóa **một lần** lúc tạo.)

### 1.4 Thân lỗi: ProblemDetails

Mọi lỗi (của Gateway lẫn của service) là `Content-Type: application/problem+json` với **đúng** các trường:

```json
{
  "type": "https://envirowatch.local/problems/invalid-region",
  "title": "Invalid region",
  "status": 400,
  "detail": "Region must be a lowercase slug (for example 'hanoi') or a GUID in the form xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx.",
  "traceId": "0HNPTMSAPAL0U:00000009"
}
```

| Trường | Dùng thế nào |
|---|---|
| `type` | **Khóa để rẽ nhánh trong code.** Phần sau `/problems/` là mã lỗi ổn định (`invalid-region`, `too-many-requests`...). Danh mục đầy đủ ở Phụ lục A |
| `title` | Tiêu đề ngắn tiếng Anh |
| `status` | Trùng mã HTTP |
| `detail` | Câu viết sẵn, tiếng Anh, **không** phản chiếu input. Không rẽ nhánh theo `detail` (hai nguồn có thể viết khác nhau cho cùng `type`: ví dụ `unauthorized` của Gateway và của Identity) |
| `traceId` | Mã để báo lỗi |

**Báo lỗi cho backend** cần cả hai: `traceId` trong thân **và** header `X-Request-Id` của phản hồi (Gateway luôn gắn). Với lỗi do Gateway sinh ra, hai giá trị trùng nhau; với lỗi do service sinh ra,
`traceId` là mã nội bộ của service (dạng `0HNP…:0000000D`) — đó là lý do cần cả hai.

Không ProblemDetails: `204` (không có thân), và `502 / 503 / 504` của hạ tầng vẫn là ProblemDetails do Gateway sinh (`upstream-unavailable`, `service-unavailable`, `upstream-timeout`) **[theo mã]**.

Viết hàm đọc lỗi một lần:

```ts
// [ví dụ minh họa, chưa chạy]
export class ApiError extends Error {
  constructor(public status: number, public code: string, public detail: string,
              public traceId?: string, public requestId?: string, public retryAfter?: number) { super(code); }
}
async function toApiError(res: Response): Promise<ApiError> {
  let body: any = {};
  try { body = await res.json(); } catch { /* thân rỗng hoặc không phải JSON */ }
  const code = typeof body.type === 'string' ? body.type.split('/problems/')[1] ?? 'unknown' : 'unknown';
  const ra = Number(res.headers.get('Retry-After'));
  return new ApiError(res.status, code, body.detail ?? '', body.traceId,
                      res.headers.get('X-Request-Id') ?? undefined, Number.isFinite(ra) ? ra : undefined);
}
```

### 1.5 Lỗi chung (áp dụng cho mọi route, không lặp lại ở §3)

| Mã | `type` | Khi nào | Nguồn |
|---|---|---|---|
| 400 | `invalid-request` | Gateway không đọc được request | Gateway |
| 401 | `unauthorized` | Route cần đăng nhập mà thiếu / sai / hết hạn token. Header `WWW-Authenticate: Bearer`. **Cũng xảy ra trên route công khai nếu BẠN GỬI token sai** (ví dụ `GET /api/environmental/regions` + `Bearer garbage` → 401, không bị hạ xuống ẩn danh) **[đã kiểm]**. Ngoại lệ: `R7–R10` (`/auth/*`) **bỏ qua** header `Authorization` **[đã kiểm]** | Gateway hoặc Identity / Notification |
| 403 | `forbidden` | Đã đăng nhập nhưng sai vai trò (R16–R21) | Gateway **[đã kiểm]** |
| 404 | `not-found` | Đường / method không khai báo | Gateway |
| 413 | `payload-too-large` | Thân > 32 KB (Gateway) **[đã kiểm]**. Identity còn giới hạn 16 KB → `400 invalid-body` | Gateway |
| 429 | `too-many-requests` | Vượt hạn mức Gateway (§6) | Gateway **[đã kiểm]** |
| 502 / 503 / 504 | `upstream-unavailable` / `service-unavailable` / `upstream-timeout` | Service phía sau sập / chậm (timeout 10 s) | Gateway **[theo mã]** |

Nếu bạn gửi `Authorization` sai trên route công khai thì UI nên coi đó là "phiên đã hỏng" (xóa token, xem §2.6), không phải lỗi dữ liệu.

---

## 2. Xác thực

### 2.1 Vòng đời token (số liệu thật)

| | |
|---|---|
| Access token | JWT HS256, **15 phút** (`expiresIn: 900`). Gateway chấp nhận thêm **30 s** lệch đồng hồ (skew), nên token còn sống tới `exp + 30 s` |
| Refresh token | Chuỗi mờ `ewr_…`. **Hạn trượt 7 ngày**, **tuyệt đối 30 ngày kể từ lần đăng nhập** (xoay vòng không kéo dài vượt 30 ngày). Trường `refreshTokenExpiresAt` cho biết hạn hiện tại |
| Claims trong JWT | `sub` (id người dùng), `role` (`user` \| `developer` \| `admin`), `exp`, `iat`, `nbf`, `jti`, `iss`, `aud`, `tv`. **Không có email.** Vue có thể giải mã payload để hiển thị vai trò, nhưng **không được tin vào nó để bảo mật** — server mới là bên quyết định |
| Phản hồi mang token | `Cache-Control: no-store`, `Pragma: no-cache` |

### 2.2 Các thao tác

Tất cả qua Gateway. Chi tiết trường ở §3.3.

**Đăng ký** `POST /api/identity/auth/register` **[đã kiểm]** — thành công `201`, **không** trả token (phải đăng nhập tiếp):

```http
POST /api/identity/auth/register
Content-Type: application/json

{"email":"fe-doc1@test.invalid","password":"<password-15-128-chars>","displayName":"FE Doc"}
```
```json
{"id":"0973c197-e975-4835-b1ab-818a091ecabb","email":"fe-doc1@test.invalid","displayName":"FE Doc","role":"user","createdAt":"2026-11-08T16:41:14.2609422+00:00"}
```

**Đăng nhập** `POST /api/identity/auth/login` **[đã kiểm]** → `200`:

```json
{
  "accessToken": "<access-token>",
  "tokenType": "Bearer",
  "expiresIn": 900,
  "accessTokenExpiresAt": "2026-11-08T16:56:14.7539875+00:00",
  "refreshToken": "<refresh-token>",
  "refreshTokenExpiresAt": "2026-11-15T16:41:14.7539875+00:00",
  "user": { "id": "0973c197-…", "email": "fe-doc1@test.invalid", "displayName": "FE Doc", "role": "user", "createdAt": "2026-11-08T16:41:14.260942+00:00" }
}
```

**Làm mới** `POST /api/identity/auth/refresh` thân `{"refreshToken":"<refresh-token>"}` → `200` cùng hình dạng như đăng nhập, **kèm refresh token MỚI** (token cũ chết ngay). `401 invalid-refresh-token` nếu token sai / hết hạn / đã thu hồi **[đã kiểm]**.

**Đăng xuất** `POST /api/identity/auth/logout` thân `{"refreshToken":"…"}` → **luôn `204`**, kể cả token rác (không cho biết token có hợp lệ) **[đã kiểm]**. Chỉ thu hồi *họ token* của thiết bị đó;
access token đang giữ vẫn sống tới hết 15 phút (đánh đổi có chủ đích).

**Đổi mật khẩu** `POST /api/identity/me/password` thân `{"currentPassword","newPassword"}` → `204` **[đã kiểm]**. Sau đó: access token cũ → `401` ở `/me`; **mọi** refresh token cũ → `401`; đăng nhập bằng mật khẩu mới → `200`.
UI phải đưa người dùng về màn hình đăng nhập sau khi đổi mật khẩu thành công.

**Hồ sơ** `GET /api/identity/me` → `{id,email,displayName,role,createdAt}`; `PATCH` thân `{"displayName"}` → hồ sơ mới **[đã kiểm]**.

### 2.3 Dùng lại refresh token = thu hồi cả họ **[đã kiểm]**

Refresh token **dùng một lần**. Nếu một token đã được xoay vòng mà bị gửi lại, server coi đó là bị đánh cắp và **thu hồi cả họ**: mọi refresh token của phiên đó chết,
và access token đang giữ cũng bị `401` ngay (vì `token_version` tăng). Đã chứng kiến:

1. Đăng nhập → `RT1`. Làm mới bằng `RT1` → `200`, được `RT2`.
2. Gửi lại `RT1` → `401 invalid-refresh-token`.
3. Gửi `RT2` (hợp lệ!) → `401 invalid-refresh-token`. Access token mới nhất → `401 unauthorized` ở `/me`.

**Không có thời gian ân hạn.** Hai request làm mới *song song* với cùng một refresh token cũng bị coi là dùng lại: thử thật, hai `curl` đồng thời → một `200`, một `401`,
và refresh token mà request thắng nhận được **cũng bị vô hiệu ngay sau đó** (`401`). Hệ quả: **hai tab cùng làm mới cùng lúc sẽ đăng xuất người dùng.** Đây là lý do của §2.5.

### 2.4 Quy tắc mật khẩu / email / tên (kiểm ở server; UI chỉ nên kiểm sớm để gợi ý)

| | Quy tắc | Mã lỗi |
|---|---|---|
| Mật khẩu | 15–128 **ký tự** (đếm theo ký tự Unicode, không theo byte; tiếng Việt có dấu thoải mái); không ký tự điều khiển; không phải mật khẩu phổ biến / lặp (ít hơn 4 ký tự khác nhau); không trùng email hoặc phần trước `@`; không trim khoảng trắng; chuẩn hóa NFC | `400 invalid-password` **[đã kiểm]** |
| Email | ASCII in được, ≤ 254 ký tự, phần trước `@` ≤ 64, đúng một `@`, không `" < > , ; ( ) \ [ ] :` hay khoảng trắng; **không phân biệt hoa thường** (lưu chữ thường: `FE-Doc1@…` trùng `fe-doc1@…`) | `400 invalid-email`; trùng → `409 email-taken` **[đã kiểm]** |
| Tên hiển thị | Bắt buộc, 1–100 ký tự sau khi trim; **từ chối** ký tự điều khiển / định dạng / xuống dòng (không tự làm sạch) | `400 invalid-display-name` |
| Thân JSON | ≤ 16 KB, đúng kiểu; trường thừa (kể cả `role`) bị bỏ qua | `400 invalid-body` **[đã kiểm]** |

### 2.5 Throttle đăng nhập (theo email) — **429 khác với 429 của Gateway**

5 lần sai liên tiếp cho cùng một email → khóa **1 phút**; mỗi lần sai tiếp theo gấp đôi, tối đa **15 phút**; lần sai cuối cũ hơn 1 giờ thì đếm lại. Trong lúc khóa, **mật khẩu đúng vẫn bị `429`**.
Áp cả cho email không tồn tại (để không lộ email nào có thật). **[đã kiểm]** — 5 lần sai (đều `401 invalid-credentials`), lần 6 với mật khẩu **đúng**:

```
HTTP/1.1 429 Too Many Requests
Content-Type: application/problem+json
Retry-After: 60
Access-Control-Allow-Origin: http://localhost:5173
Access-Control-Expose-Headers: Retry-After,X-Request-Id

{"type":"https://envirowatch.local/problems/too-many-attempts","title":"Too many attempts","status":429,"detail":"Too many attempts. Wait before trying again.","traceId":"0HNPTMSAN4M78:0000001B"}
```

| `type` của 429 | Ý nghĩa | Phạm vi | UI |
|---|---|---|---|
| `too-many-attempts` | Throttle đăng nhập / endpoint băm mật khẩu quá tải (4 chạy + 16 chờ) | theo **email** (đăng nhập) hoặc toàn dịch vụ | "Thử lại sau N giây" và khóa form; **không** tự động thử lại |
| `too-many-requests` | Hạn mức của Gateway (§6) | theo **IP** hoặc **người dùng** | Đếm ngược theo `Retry-After`; xem §6.3 |

Rẽ nhánh theo `type`, không theo mã `429`. Cả hai đều có `Retry-After` (giây).

Đăng nhập sai email / sai mật khẩu đều trả **cùng** `401 invalid-credentials` — UI không được (và không thể) nói "email không tồn tại". Tài khoản bị admin vô hiệu hóa → `403 account-disabled` **[đã kiểm]**.

### 2.6 Hướng dẫn cho Vue

#### Lưu token ở đâu và vì sao

| Lựa chọn | Đánh giá cho dự án này |
|---|---|
| **Cookie httpOnly** | **Không dùng được**: token trả trong thân JSON, CORS không cho credentials, backend không đặt cookie |
| Chỉ trong bộ nhớ (biến JS) | An toàn nhất trước XSS đánh cắp token, nhưng **mất khi tải lại trang / mở tab mới** và các tab không chia sẻ được → mỗi tab phải tự làm mới → trực tiếp gây đụng độ §2.3 |
| `sessionStorage` | Không chia sẻ giữa các tab → lỗi tương tự |
| **`localStorage`** (khuyến nghị) | Chia sẻ giữa tab, sống qua tải lại; nhược điểm: XSS đọc được. Chấp nhận có điều kiện |

**Khuyến nghị:** lưu một khóa duy nhất, ví dụ `ew.session` = `{accessToken, accessExpiresAt, refreshToken, refreshExpiresAt}` trong `localStorage`. Lý do: kẻ tấn công có XSS có thể gọi API
ngay trong trang (dùng token ở bộ nhớ cũng vậy), nên giấu access token trong bộ nhớ mua được rất ít so với độ phức tạp thêm vào; refresh token là thứ giá trị cao,
nhưng để đa tab chạy đúng thì nó phải nằm ở nơi các tab đọc được. Giảm rủi ro XSS bằng: **không bao giờ dùng `v-html` với dữ liệu từ API** (đặc biệt `title` / `body` thông báo — xem §5), CSP chặt cho trang Vue,
ít phụ thuộc bên thứ ba. Nếu nhóm chọn phương án chặt hơn (token chỉ trong bộ nhớ), phải chấp nhận người dùng đăng nhập lại mỗi lần tải lại trang.

Tính hạn bằng **thời gian nhận phản hồi + `expiresIn`** (đồng hồ của máy người dùng có thể lệch so với `accessTokenExpiresAt` của server). Làm mới chủ động khi còn ≤ 60 giây.

#### Làm mới MỘT LẦN DUY NHẤT giữa các tab: Web Locks API

```ts
// [ví dụ minh họa, chưa chạy] — khóa tên 'ew-refresh' được chia sẻ giữa mọi tab cùng origin.
async function refreshSession(seenRefreshToken: string): Promise<Session> {
  return navigator.locks.request('ew-refresh', async () => {
    const current = readSession();                          // đọc lại localStorage SAU khi có khóa
    if (!current) throw new SessionEnded();
    if (current.refreshToken !== seenRefreshToken) return current; // tab khác đã làm mới trong lúc ta chờ khóa → dùng kết quả của nó
    const res = await fetch(`${BASE}/api/identity/auth/refresh`, {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ refreshToken: current.refreshToken }),
    });
    if (!res.ok) {
      const err = await toApiError(res);
      // Tab khác có thể đã xoay token giữa lúc ta đọc và lúc server xử lý → đọc lại trước khi kết luận.
      const again = readSession();
      if (again && again.refreshToken !== current.refreshToken) return again;
      throw err;                                            // 401 invalid-refresh-token → hết phiên thật
    }
    const session = toSession(await res.json());
    writeSession(session);                                  // ghi localStorage; các tab khác nhận qua sự kiện 'storage'
    return session;
  });
}
```

Điểm mấu chốt: (1) **so sánh refresh token đã thấy với giá trị trong storage sau khi có khóa**; (2) mọi request của mọi tab đang chờ đều dùng chung một lời gọi (gộp "single-flight" trong tab:
giữ một `Promise` đang chạy); (3) không bao giờ gọi `refresh` ngoài khối khóa.

**Phương án dự phòng** khi `navigator.locks` không tồn tại (trình duyệt rất cũ, hoặc ngữ cảnh không an toàn — `http://localhost` là ngữ cảnh an toàn nên dev vẫn có Web Locks):
dùng "hợp đồng thuê" trong `localStorage` — ghi `ew.refresh.lease = {tabId, expiresAt: now+10s}`, đọc lại sau ~50 ms (đủ để thấy tab khác ghi đè), chỉ chạy nếu vẫn là `tabId` của mình; không thì chờ ngẫu nhiên 100–500 ms
rồi quay lại bước "đọc storage, nếu refresh token đã đổi thì dùng luôn". **Phương án này giảm chứ không loại bỏ được đua**; nếu hai tab vẫn đụng nhau thì người dùng bị đăng xuất (§2.3) — đó là rủi ro chấp nhận được
cho trình duyệt cũ. [chưa kiểm — cần thử trên trình duyệt thật].

Kênh báo cho tab khác (tùy chọn, để cập nhật UI tức thì): `BroadcastChannel('ew-auth')` với thông điệp `session-updated` / `signed-out`. Sự kiện `storage` của `localStorage` đủ để giữ đồng bộ nếu không muốn thêm kênh.

#### Khi nào làm mới, khi nào dừng

```
gọi API với access token
  └─ 401 (type = unauthorized) ?
       ├─ chưa thử làm mới cho request này → refreshSession() → thử lại ĐÚNG MỘT LẦN
       │     └─ vẫn 401 → xóa phiên, chuyển về /login, KHÔNG lặp
       └─ refreshSession() ném 401 invalid-refresh-token → xóa phiên, về /login
```

Quy tắc:

- **Chỉ thử lại một lần** cho mỗi request gốc. Đánh dấu request đã thử (`retried = true`); lần hai bị `401` thì thôi.
- **Không** làm mới khi lỗi đến từ chính `/auth/*` (đăng nhập sai mật khẩu trả `401 invalid-credentials` — đó không phải token hết hạn) hay khi `type` khác `unauthorized`.
- **Không** thử lại khi `403` (sai vai trò: làm mới không giúp được, trừ trường hợp vai trò vừa đổi — xem dưới), `404`, `429`, `5xx`.
- Làm mới chủ động (≤ 60 s trước hạn) để hầu hết request không bao giờ thấy `401`.
- Đồng bộ hóa: sau khi xóa phiên ở một tab, các tab khác (nhận sự kiện `storage`) cũng phải về `/login`.
- `401` ở route công khai (`E1–E6`, `alert-rules`) khi bạn gửi token nghĩa là token hỏng → cũng đi theo luồng làm mới ở trên. Nếu người dùng chưa đăng nhập thì **đừng gửi header `Authorization`** (không gửi token rỗng).

**Vai trò đổi giữa phiên [đã kiểm]:** token cũ mang vai trò cũ. Sau khi admin cấp `admin` cho người dùng, token cũ vẫn bị `403` ở `/admin/...` (Gateway lọc theo claim `role`);
phải **đăng nhập lại hoặc làm mới** để có token mới mang vai trò mới. UI nên làm mới token khi gặp `403 forbidden` ở một route vừa hiện ra cho người dùng, thử đúng một lần.

**Vô hiệu hóa tài khoản [đã kiểm]:** `/api/identity/me` → `401`; đăng nhập → `403 account-disabled`; làm mới → `401 invalid-refresh-token`.

---

## 3. Bảng đầy đủ 25 route của Gateway

Nguồn: `ReverseProxy:Routes` trong `src/Gateway/EnviroWatch.Gateway/appsettings.json`. Cột "Đăng nhập" / "Role" là `AuthorizationPolicy` của route
(`anonymous` / `gateway-user` / `gateway-developer` / `gateway-admin`); "Rate limit" là `RateLimiterPolicy` (số liệu ở §6).

### 3.1 Tổng hợp

| # | Tên route | Method | Đường dẫn công khai | Đăng nhập? | Role | Rate limit |
|---|---|---|---|---|---|---|
| R1 | `env-regions` | GET | `/api/environmental/regions` | không | — | `data` |
| R2 | `env-metrics` | GET | `/api/environmental/metrics` | không | — | `data` |
| R3 | `env-current` | GET | `/api/environmental/regions/{region}/current` | không | — | `data` |
| R4 | `env-history` | GET | `/api/environmental/regions/{region}/history` | không | — | `data` |
| R5 | `env-map` | GET | `/api/environmental/map` | không | — | `data` |
| R6 | `env-fires` | GET | `/api/environmental/fires` | không | — | `data` |
| R7 | `id-register` | POST | `/api/identity/auth/register` | không (bỏ qua `Authorization`) | — | `auth-strict` |
| R8 | `id-login` | POST | `/api/identity/auth/login` | không (bỏ qua `Authorization`) | — | `auth-strict` |
| R9 | `id-refresh` | POST | `/api/identity/auth/refresh` | không (bỏ qua `Authorization`) | — | `auth-token` |
| R10 | `id-logout` | POST | `/api/identity/auth/logout` | không (bỏ qua `Authorization`) | — | `auth-token` |
| R11 | `id-alert-rules` | GET | `/api/identity/alert-rules` | không | — | `data` |
| R12 | `id-me` | GET, PATCH | `/api/identity/me` | **có** | mọi vai trò | `account` |
| R13 | `id-password` | POST | `/api/identity/me/password` | **có** | mọi vai trò | `auth-strict` |
| R14 | `id-subscriptions` | GET | `/api/identity/me/subscriptions` | **có** | mọi vai trò | `account` |
| R15 | `id-subscription` | PUT, DELETE | `/api/identity/me/subscriptions/{region}` | **có** | mọi vai trò | `account` |
| R16 | `id-api-keys` | GET, POST | `/api/identity/me/api-keys` | **có** | `developer`, `admin` | `account` |
| R17 | `id-api-key` | DELETE | `/api/identity/me/api-keys/{id}` | **có** | `developer`, `admin` | `account` |
| R18 | `id-admin-users` | GET | `/api/identity/admin/users` | **có** | `admin` | `account` |
| R19 | `id-admin-disable` | POST | `/api/identity/admin/users/{id}/disable` | **có** | `admin` | `account` |
| R20 | `id-admin-enable` | POST | `/api/identity/admin/users/{id}/enable` | **có** | `admin` | `account` |
| R21 | `id-admin-role` | PUT | `/api/identity/admin/users/{id}/role` | **có** | `admin` | `account` |
| R22 | `notif-list` | GET | `/api/notifications` | **có** | mọi vai trò | `account` |
| R23 | `notif-unread-count` | GET | `/api/notifications/unread-count` | **có** | mọi vai trò | `account` |
| R24 | `notif-read` | POST | `/api/notifications/{id}/read` | **có** | mọi vai trò | `account` |
| R25 | `notif-read-all` | POST | `/api/notifications/read-all` | **có** | mọi vai trò | `account` |

Route `R1–R6` chấp nhận thêm `X-Api-Key` (§1.3) — không dùng từ trình duyệt. `R11` không chấp nhận API key.
Header đăng nhập: `Authorization: Bearer <access-token>`. Lỗi chung (§1.5) áp dụng cho mọi dòng; các bảng dưới chỉ liệt kê lỗi **riêng** của route.

### 3.2 Nhóm Environmental (R1–R6) — công khai, `data`

Mọi phản hồi thành công là `200`. `{region}` là **slug viết thường** (`hanoi`) hoặc GUID dạng `xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx`; slug phân biệt hoa thường:
`Hanoi` → `400 invalid-region`; slug đúng dạng nhưng không có (`nowhere`) → `404 region-not-found` **[đã kiểm]**. **Khuyến nghị: dùng slug trên URL của Vue** (`?region=hcmc`).

| # | Yêu cầu | Phản hồi `200` | Lỗi riêng |
|---|---|---|---|
| R1 | — | `RegionDto[]` — **28** phần tử `{id, slug, name, country, lat, lon}` **[đã kiểm]** | — |
| R2 | — | `{groups:[{id,label}], metrics: MetricInfoDto[13]}` — mỗi metric `{metric,label,short,unit,group,decimals,standard,illustrative,note,bands:[{upTo,label,level,color}]}`; `upTo: null` là vô cùng; `note` thường `null`, riêng `rainfall` có ghi chú "Approximately the average mm per hour; not total rainfall." **[đã kiểm]** | — |
| R3 | path `region` | `{region:{id,slug,name,country}, updatedAt, metrics: CurrentMetricDto[13]}` — luôn **13** phần tử theo thứ tự cố định; mỗi phần tử `{metric,label,short,unit,value,display,recordedAt,source,stale,category:{label,level,color}}`. Metric chưa có dữ liệu: `value`, `display`, `recordedAt`, `source`, `stale`, `category` đều `null`, `updatedAt` cũng `null` nếu không có metric nào **[theo mã, chưa gọi thật]** | `400 invalid-region`, `404 region-not-found` **[đã kiểm]** |
| R4 | path `region`; query `metric` (**bắt buộc**, một trong 13 mã §7.2); `hours` (nguyên, 1..720, mặc định 24). Mỗi tham số **tối đa một lần** | `{region, metric, unit, hours, bucket, from, to, points:[{t,avg,min,max,count}]}`. `bucket` là chu kỳ ISO-8601: `PT15M`, `PT30M`, `PT1H`, `PT3H`, `PT6H` (server tự chọn sao cho ≤ 200 điểm). Bucket rỗng bị **bỏ** (có thể có khoảng trống, `points` có thể `[]`). `avg` không làm tròn (ví dụ `101.33333333333333`) — tự làm tròn khi hiển thị **[đã kiểm]** | `400 invalid-region`, `400 invalid-metric`, `400 invalid-hours` (721 → lỗi), `404 region-not-found` **[đã kiểm]** |
| R5 | — | `MapEntryDto[]` — **28** phần tử `{id,slug,name,country,lat,lon,aqi,aqiRecordedAt,category,pm25,temperature,humidity,wind,windDirection:{degrees,simulated:true},activeAlerts}`. `activeAlerts` hiện **luôn `null`** (chưa có số — không phải 0); `windDirection` là **dữ liệu mô phỏng**. Region chưa có AQI: `aqi: null`, `category: {label:"No data", level:null, color:"#9e9e9e"}` **[đã kiểm; nhánh No data theo mã]** | — |
| R6 | — | `{generatedFor:"2026-11-08", hotspots:[{id,lat,lon,brightness,frp,zone}], simulated:true, source:"simulated-firms"}` — **điểm cháy mô phỏng**, đổi theo ngày UTC; UI phải ghi nhãn "simulated" **[đã kiểm]** | — |

Ví dụ R3 (rút gọn) **[đã kiểm]**:

```json
{"region":{"id":"b0000001-0000-4000-8000-000000000001","slug":"hanoi","name":"Hanoi","country":"Vietnam"},
 "updatedAt":"2026-11-07T13:53:20.277207+00:00",
 "metrics":[
  {"metric":"aqi","label":"Air Quality Index (US)","short":"AQI","unit":"","value":95,"display":"95",
   "recordedAt":"2026-11-07T13:53:20.277207+00:00","source":"simulated","stale":true,
   "category":{"label":"Moderate","level":1,"color":"#b78900"}},
  {"metric":"pm10","label":"PM10","short":"PM10","unit":"µg/m³","value":48.16,"display":"48.2", "…":"…"} ]}
```

Lưu ý: hiển thị `display` (đã làm tròn theo `decimals` của metric), **không** hiển thị `value` thô (`48.16`). `stale: true` khi số đo cũ hơn 30 phút. `category.level` 0..5, `color` là mã hex do server cấp.

Ví dụ lỗi R4 **[đã kiểm]**:

```json
{"type":"https://envirowatch.local/problems/invalid-hours","title":"Invalid hours","status":400,"detail":"Query parameter 'hours' must be a whole number from 1 to 720.","traceId":"0HNPTMSAPAL0U:0000000C"}
```

### 3.3 Nhóm Identity (R7–R21)

#### Xác thực ẩn danh (R7–R11)

| # | Yêu cầu (JSON) | Thành công | Lỗi riêng |
|---|---|---|---|
| R7 | `{email, password, displayName}` — cả ba bắt buộc | `201` `ProfileDto` `{id,email,displayName,role,createdAt}`; **không** có token, **không** có `Location` | `400 invalid-body`, `invalid-email`, `invalid-password`, `invalid-display-name`; `409 email-taken`; `429 too-many-attempts` (endpoint băm mật khẩu quá tải) |
| R8 | `{email, password}` | `200` `TokenResponse` (§2.2) | `400 invalid-body`; `401 invalid-credentials`; `403 account-disabled`; `429 too-many-attempts` (có `Retry-After`) |
| R9 | `{refreshToken}` | `200` `TokenResponse` mới | `400 invalid-body`; `401 invalid-refresh-token` |
| R10 | `{refreshToken}` (thân sai / token rác vẫn được) | `204` không thân | — |
| R11 | — | `200` `AlertRuleDto[]` — **11** luật: `{id,code,name,severity,kind:"single"\|"composite",conditions:[{metric,comparator:">=",threshold}]}` | — |

Ví dụ R11 (một phần tử) **[đã kiểm]**: `{"id":"a1000001-0000-4000-8000-000000000001","code":"aqi-unhealthy","name":"Unhealthy air quality","severity":"warning","kind":"single","conditions":[{"metric":"aqi","comparator":">=","threshold":151}]}`.
Dùng `code` làm khóa (là thứ gửi lên khi đăng ký thông báo); `id` Guid chỉ dùng khi khớp với `rule.id` trong thông báo.

#### Tài khoản (R12–R13)

| # | Yêu cầu | Thành công | Lỗi riêng |
|---|---|---|---|
| R12 | GET: —. PATCH: `{displayName}` | `200` `ProfileDto` | PATCH: `400 invalid-body`, `invalid-display-name` [theo mã]; `401 unauthorized` |
| R13 | `{currentPassword, newPassword}` | `204` | `400 invalid-body`, `invalid-current-password` **[đã kiểm]**, `invalid-password`; `429 too-many-attempts` |

#### Subscription (R14–R15) — nghiệp vụ ở §4

| # | Yêu cầu | Thành công | Lỗi riêng |
|---|---|---|---|
| R14 | — | `200` `SubscriptionDto[]` (có thể `[]`) | — |
| R15 PUT | path `region` (slug / Guid). Thân `{minSeverity?, rules?, enabled?}`: `minSeverity` `"warning"`\|`"critical"` (mặc định `warning`); `rules` mảng **mã luật** không rỗng, không trùng — thiếu hoặc `null` = **mọi luật**; `enabled` bool (mặc định `true`) | `201` nếu tạo mới, `200` nếu cập nhật; thân `SubscriptionDto` | `400 invalid-body`, `invalid-region`, `invalid-severity`, `invalid-rules` (kể cả `[]`), `ineffective-subscription` **[đã kiểm]**; `404 region-not-found` **[đã kiểm]**; `409 subscription-limit-reached` (tối đa 10 vùng) [theo mã] |
| R15 DELETE | path `region` | `204` | `400 invalid-region`, `404 region-not-found`, `404 subscription-not-found` (xóa lần hai) **[đã kiểm]** |

`SubscriptionDto`:

```json
{"region":{"id":"b0000001-0000-4000-8000-000000000003","slug":"danang","name":"Da Nang","country":"Vietnam"},
 "minSeverity":"warning",
 "rules":[{"id":"a1000001-0000-4000-8000-000000000001","code":"aqi-unhealthy","name":"Unhealthy air quality","severity":"warning"},
          {"id":"a1000002-0000-4000-8000-000000000001","code":"respiratory-risk","name":"Respiratory risk (polluted + humid air)","severity":"warning"}],
 "enabled":true,"createdAt":"2026-11-08T16:41:41.290992+00:00","updatedAt":"2026-11-08T16:41:41.437673+00:00"}
```

`rules: null` (giữ `null` trong JSON, không bỏ trường) nghĩa là *mọi luật* **[đã kiểm]**.

#### API key (R16–R17) — chỉ `developer` / `admin`

| # | Yêu cầu | Thành công | Lỗi riêng |
|---|---|---|---|
| R16 GET | — | `200` `ApiKeyDto[]` `{id,name,prefix,scopes:["read"],createdAt,lastUsedAt,revokedAt}` — **không** có khóa đầy đủ | `403 forbidden` nếu vai trò `user` **[đã kiểm]** |
| R16 POST | `{name}` (1–100 ký tự) | `201` `{id,name,prefix,key,scopes,createdAt}` — **`key` đầy đủ chỉ xuất hiện ở phản hồi này**; `Cache-Control: no-store`. UI phải bắt người dùng sao chép ngay, không lưu | `400 invalid-body`, `invalid-api-key-name`; `409 api-key-limit-reached` (tối đa 5 khóa đang dùng) [theo mã] |
| R17 | path `id` (Guid) | `204`; **idempotent** — thu hồi lần hai một khóa của chính mình vẫn `204` **[đã kiểm]** | `404 api-key-not-found` khi id sai định dạng, không tồn tại hoặc của người khác (cùng một thân) [theo mã; chưa gọi với id lạ] |

#### Quản trị (R18–R21) — chỉ `admin`

| # | Yêu cầu | Thành công | Lỗi riêng |
|---|---|---|---|
| R18 | query `page` (≥1, mặc định 1), `pageSize` (1..100, mặc định 50), `role` (`user`\|`developer`\|`admin`), `status` (`active`\|`disabled`); mỗi tham số tối đa một lần | `200` `{items: AdminUserDto[], page, pageSize, total}` | `400 invalid-query` **[đã kiểm]**; `403 forbidden` **[đã kiểm]** |
| R19 | path `id`; thân tùy chọn `{reason}` (≤ 200 ký tự) | `200` `AdminUserDto` | `400 invalid-body`, `invalid-reason`; `404 user-not-found`; `409 cannot-modify-self` **[đã kiểm]**, `cannot-modify-admin` |
| R20 | path `id` | `200` `AdminUserDto` | `404 user-not-found` **[đã kiểm]**; `409 cannot-modify-self` |
| R21 | `{role}` — chỉ `"user"` hoặc `"developer"` | `200` `AdminUserDto` | `400 invalid-body`, `invalid-role` **[đã kiểm]**; `404 user-not-found`; `409 cannot-modify-self`, `cannot-modify-admin` |

`AdminUserDto` **[đã kiểm]**: `{id,email,displayName,role,status:"active"|"disabled",createdAt,disabledAt,disabledBy,disabledReason}` (có email đầy đủ — chỉ hiện ở màn admin). Admin **không** cấp / gỡ vai trò `admin` qua API
(chỉ qua dòng lệnh server, §10.3). Vô hiệu hóa hoặc đổi vai trò làm token của người đó thay đổi hiệu lực theo §2.6.

### 3.4 Nhóm Notifications (R22–R25) — nghiệp vụ ở §5

| # | Yêu cầu | Thành công | Lỗi riêng |
|---|---|---|---|
| R22 | query tùy chọn: `limit` (1..50, mặc định 20), `unread` (`true`\|`false`), `cursor` (chuỗi mờ lấy từ `nextCursor`) | `200` `{items: NotificationDto[], nextCursor: string\|null}` | `400 invalid-limit`, `invalid-unread`, `invalid-cursor` **[đã kiểm]** |
| R23 | — | `200` `{unread: number, capped: boolean}` | — |
| R24 | path `id` (Guid dạng có gạch nối) | `200` `NotificationDto` (với `readAt` đã đặt) | `404 notification-not-found` (id lạ / của người khác / sai định dạng — **cùng một thân**) **[đã kiểm]** |
| R25 | thân JSON `{"upTo":"<id>"}` **bắt buộc**, `Content-Type: application/json` | `200` `{marked: number}` | `400 invalid-request` (thiếu thân / sai kiểu / thiếu `Content-Type` JSON), `404 notification-not-found` (`upTo` lạ / của người khác), `413 payload-too-large` (> 4 KB) **[đã kiểm trừ 413]** |

`NotificationDto` **[đã kiểm]**:

```json
{"id":"a1bec449-2332-42de-b276-35189b1e1923",
 "kind":"single",                       // "single" | "composite"
 "severity":"warning",                  // "warning" | "critical"
 "title":"[EnviroWatch] WARNING: Unhealthy air quality in Da Nang",
 "body":"Unhealthy air quality has been detected in Da Nang, Vietnam.\n\n  Severity:  Warning\n  Since:     2026-11-08 10:10 UTC\n  Reading:   AQI 170 (threshold >= 151)\n\nWhat to do: Limit prolonged outdoor activity; sensitive groups should stay indoors.",
 "region":{"slug":"danang","name":"Da Nang","country":"Vietnam"},
 "rule":{"id":"a1000001-0000-4000-8000-000000000001","code":"aqi-unhealthy","name":"Unhealthy air quality"},
 "conditions":[{"metric":"aqi","name":"AQI","unit":"","value":170,"threshold":151,"comparator":">="}],
 "advice":"Limit prolonged outdoor activity; sensitive groups should stay indoors.",
 "since":"2026-11-08T10:10:00Z",       // bắt đầu của đợt cảnh báo (UTC)
 "createdAt":"2026-11-08T16:42:02.360474Z", // lúc thông báo đến (UTC) — khóa sắp xếp
 "readAt":null}                         // hoặc chuỗi thời gian UTC
```

Phản hồi **không** chứa Guid vùng, email, id người dùng hay id subscription (chủ đích). Thông báo luôn bằng tiếng Anh; `body` là văn bản thuần nhiều dòng (`\n`) — xem §5.

### 3.5 Kiểu TypeScript gợi ý

```ts
// [rút từ DTO trong mã; chưa chạy tsc]
type Problem = { type: string; title: string; status: number; detail: string; traceId: string };
type Role = 'user' | 'developer' | 'admin';
type Profile = { id: string; email: string; displayName: string; role: Role; createdAt: string };
type TokenResponse = { accessToken: string; tokenType: 'Bearer'; expiresIn: number; accessTokenExpiresAt: string;
                       refreshToken: string; refreshTokenExpiresAt: string; user: Profile };
type Severity = 'warning' | 'critical';
type RegionRef = { id: string; slug: string; name: string; country: string };
type RuleRef = { id: string; code: string; name: string; severity: Severity };
type Subscription = { region: RegionRef; minSeverity: Severity; rules: RuleRef[] | null; enabled: boolean; createdAt: string; updatedAt: string };
type Category = { label: string; level: number | null; color: string };
type CurrentMetric = { metric: string; label: string; short: string; unit: string; value: number | null; display: string | null;
                       recordedAt: string | null; source: string | null; stale: boolean | null; category: Category | null };
type NotificationItem = { id: string; kind: 'single' | 'composite'; severity: Severity; title: string; body: string;
  region: { slug: string; name: string; country: string }; rule: { id: string; code: string; name: string };
  conditions: { metric: string; name: string; unit: string; value: number; threshold: number; comparator: string }[];
  advice: string; since: string; createdAt: string; readAt: string | null };
type NotificationPage = { items: NotificationItem[]; nextCursor: string | null };
```

Định dạng thời gian khác nhau giữa các dịch vụ (`…+00:00` với 6–7 chữ số lẻ ở Identity / Environmental, `…Z` ở Notification). Với V8 (Node 24) `new Date(...)` đọc được tất cả **[đã kiểm]**;
trên Safari / Firefox **[chưa kiểm]** — nếu thấy `Invalid Date`, cắt phần lẻ về 3 chữ số trước khi parse.

---

## 4. Subscription: chọn vùng, ngưỡng / luật

Subscription = "gửi tôi cảnh báo của **vùng X**, từ mức **M** trở lên, cho các **luật** R". Mỗi người tối đa **10** vùng (`409 subscription-limit-reached`).

### 4.1 UI cần những gì

| Việc | Nguồn dữ liệu |
|---|---|
| Danh sách vùng để chọn | `GET /api/environmental/regions` (R1) — hoặc bảng cố định ở §7.1 |
| Danh sách luật | `GET /api/identity/alert-rules` (R11): 7 luật đơn (`kind:"single"`) + 4 luật tổ hợp (`"composite"`: nhiều điều kiện cùng lúc). Mỗi luật có `severity` `warning`/`critical` và `conditions` để vẽ "Unhealthy air quality (AQI ≥ 151)" |
| Trạng thái hiện tại | `GET /api/identity/me/subscriptions` (R14) |
| Lưu | `PUT /api/identity/me/subscriptions/{region}` (R15) — **upsert** theo vùng, `201` tạo mới / `200` cập nhật |
| Bỏ | `DELETE …/{region}` → `204` |

Quy tắc form:

- `minSeverity`: `warning` (nhận cả warning và critical) hoặc `critical` (chỉ critical). Mặc định `warning`.
- `rules`: bỏ trống / `null` = **mọi luật**. Có danh sách thì phải không rỗng (`[]` → `400 invalid-rules`) và không trùng. Gửi **mã** (`code`), không gửi Guid.
- **Tổ hợp không bao giờ kích hoạt bị từ chối:** chọn `minSeverity:"critical"` mà chỉ chọn luật `warning` (ví dụ chỉ `aqi-unhealthy`) → `400 ineffective-subscription` **[đã kiểm]**.
  UI nên vô hiệu hóa sớm: nếu `minSeverity = critical`, chỉ cho chọn các luật `critical` (hiện là `aqi-very-unhealthy` và `storm`). Danh sách này lấy từ R11, đừng cứng hóa.
- `enabled: false` = **tạm dừng** (giữ lại cấu hình, không nhận thông báo).
- Mã vùng: slug viết thường (`danang`); sai dạng → `400 invalid-region`, đúng dạng nhưng không có → `404 region-not-found` **[đã kiểm]**.

### 4.2 Hiệu lực sau ~5 giây — và chỉ từ lúc đăng ký

Thay đổi subscription được Identity gửi sang Notification bằng sự kiện nền (không đồng bộ). Số đo trước đây (CLAUDE.md, mục Đồng bộ subscription): độ trễ từ lúc `PUT` tới lúc có hiệu lực ở Notification
**trung vị ≈ 2–3 giây, lớn nhất ≈ 5 giây** (khoảng thăm dò 5 s + hàng đợi). Khi RabbitMQ hoặc Identity sập, bản cũ vẫn dùng.

Hệ quả cho UI:

1. Sau khi lưu, hiện "Đã lưu — có hiệu lực sau vài giây", **đừng** hứa tức thời.
2. **Thông báo chỉ được tạo cho những cảnh báo đến *khi bạn đang đăng ký*.** Đã kiểm **[đã kiểm]**: sau khi `DELETE` subscription, một cảnh báo mới của vùng đó **không** tạo thông báo; `PUT` lại **không** bù (backfill) các cảnh báo đã bỏ lỡ.
   Thông báo đã nhận **vẫn còn** sau khi hủy đăng ký (ba thông báo cũ vẫn liệt kê được).
3. Hủy đăng ký rồi đăng ký lại không làm hỏng chống trùng: cùng một cảnh báo (cùng luật + vùng + thời điểm bắt đầu `since`) chỉ tạo một thông báo cho mỗi người.
4. Vô hiệu hóa tài khoản không có hiệu lực tức thì ở Notification (cảnh báo vẫn có thể đến trong thời gian ngắn).

Thông báo có thể kèm email (trong dev: MailHog, không có mail nào rời máy). Cooldown email 60 phút theo (người nhận, luật, vùng) chỉ chặn **email**; **thông báo trong ứng dụng vẫn được tạo** **[đã kiểm]**
(trong lần kiểm có ba thông báo in-app, trong đó một email bị `suppressed`). Hiện chưa có xác minh email — đừng quảng bá "chúng tôi sẽ gửi email" như một cam kết (§8).

---

## 5. Thông báo (R22–R25)

### 5.1 Danh sách và phân trang bằng con trỏ

- `GET /api/notifications` trả mới nhất trước, sắp theo `createdAt` (lúc đến). **`limit`** mặc định **20**, tối đa **50** (0, 51, `abc` → `400 invalid-limit` **[đã kiểm]**).
- **`nextCursor`** là chuỗi *mờ*: lấy nguyên từ phản hồi, gửi nguyên lại ở `?cursor=`. **Không tự tạo, không phân tích, không lưu lâu dài** (tự chế → `400 invalid-cursor`). `nextCursor: null` = hết **[đã kiểm]**:

```
GET /api/notifications?limit=1                      → {"items":[N1],"nextCursor":"djEuMTc5NDE1NjEy…"}
GET /api/notifications?limit=1&cursor=djEuMTc5…     → {"items":[N2],"nextCursor":"…"}
GET /api/notifications                              → 3 mục, "nextCursor":null
```

- **`unread=true`** chỉ lấy chưa đọc (`false` = tất cả, giá trị khác → `400 invalid-unread`). Kết hợp được với `cursor`, nhưng **không** đổi bộ lọc giữa các trang của cùng một lần cuộn.
- Thông báo mới đến *trong lúc* người dùng đang cuộn xuất hiện ở đầu danh sách, không chen vào các trang sau. Để thấy chúng, tải lại trang đầu (không dùng cursor cũ).
- Hiển thị: `region.name`, `severity` (màu theo mức), `title`, `since`/`createdAt` (đổi sang múi giờ người dùng), `rule.name`, `conditions` (đã có sẵn `name`, `unit`, `value`, `threshold`, `comparator` để vẽ "AQI 170 ≥ 151").

> **XSS:** `title`, `body`, `advice` là chuỗi do hệ thống sinh nhưng đi qua nhiều tầng. **Chỉ render bằng `{{ }}`** (Vue tự escape), **không bao giờ `v-html`**.
> `body` là văn bản thuần nhiều dòng — dùng `white-space: pre-wrap` (hoặc tách theo `\n`).

### 5.2 Đếm chưa đọc

`GET /api/notifications/unread-count` → `{"unread":3,"capped":false}` **[đã kiểm]**. Giá trị đếm bị **trần 1000**: nếu có ≥ 1000 chưa đọc thì `unread: 1000, capped: true` → hiện "1000+".
Phản hồi `Cache-Control: no-store`.

### 5.3 Đánh dấu đã đọc

- **`POST /api/notifications/{id}/read`** — **idempotent**: gọi lại không đổi gì, `readAt` giữ giá trị của lần đầu **[đã kiểm]** (`readAt: "2026-11-08T16:42:27.06265Z"` ở cả hai lần gọi). Trả về thông báo đầy đủ. An toàn để gọi khi mở chi tiết, kể cả gọi trùng do mạng.
- **`POST /api/notifications/read-all`** — thân **bắt buộc** `{"upTo":"<id>"}` với `Content-Type: application/json`. `upTo` là id thông báo **mới nhất mà người dùng đang thấy**; chỉ các thông báo có thời điểm đến **≤** mốc đó được đánh dấu,
  nên thông báo đến sau mốc (người dùng chưa thấy) **không** bị đánh dấu nhầm. Trả `{"marked": n}` (số vừa đánh dấu; thông báo đã đọc từ trước không tính). Trong lần kiểm: mốc là thông báo mới nhất, một cái đã đọc, hai cái cũ chưa đọc → `{"marked":2}`; đếm lại → `0`.
  Không gửi thân → `400 invalid-request`.
- **`404 notification-not-found`** cho: id không tồn tại, id của *người khác*, id sai định dạng, `upTo` của người khác — **thân giống hệt từng byte** (cố ý, để không dò được id). UI coi mọi `404` ở đây là "thông báo không còn" và làm mới danh sách.

### 5.4 Khuyến nghị thăm dò (không có push)

Backend **không đẩy** thông báo (không WebSocket / SSE). Vue phải thăm dò:

| | Khuyến nghị | Lý do |
|---|---|---|
| Chu kỳ | `GET /api/notifications/unread-count` **mỗi 60 giây** | Hạn mức `account` là 120 yêu cầu / phút / người dùng; một tab thăm dò 30 giây chỉ tốn 1,7 %, 60 giây tốn 0,8 % (CLAUDE.md, mục Notification API) |
| Khi tab ẩn | **Dừng** khi `document.hidden`; chạy lại + gọi ngay một lần khi `visibilitychange` về hiện | Không tốn hạn mức cho tab không ai xem |
| Nhiều tab | **Chỉ một tab đại diện** thăm dò, phát kết quả cho các tab khác | Hạn mức tính theo *người dùng*, không theo tab; ~55 tab thăm dò 30 s mới chạm trần (giả định 10 thao tác / phút) |
| `429` | Đọc `Retry-After` (giây), ngừng thăm dò đúng chừng đó rồi mới tiếp tục; không thử lại dồn dập | §6 |
| Khi đếm tăng | Chỉ tải lại danh sách (R22) khi `unread` đổi hoặc người dùng mở hộp thư | Tiết kiệm |

Chọn tab đại diện bằng Web Locks, **chỉ tab đang hiện mới xin khóa và nhả khóa khi bị ẩn** (nếu tab ẩn giữ khóa thì không tab nào thăm dò). Khi tab đang giữ khóa bị đóng, khóa tự chuyển cho tab khác đang chờ:

```ts
// [ví dụ minh họa, chưa chạy] — gọi lại mỗi khi sự kiện visibilitychange báo tab hiện
function startPollingWhenVisible() {
  if (document.hidden) return;
  const stop = new AbortController();
  document.addEventListener('visibilitychange', () => { if (document.hidden) stop.abort(); }, { once: true });
  navigator.locks.request('ew-poll-unread', { signal: stop.signal }, async () => {
    const bc = new BroadcastChannel('ew-unread');
    while (!stop.signal.aborted && !document.hidden) {
      const r = await apiFetch('/api/notifications/unread-count');   // gọi ngay khi nhận khóa, rồi mỗi 60 s
      if (r.ok) bc.postMessage(await r.json());                      // các tab khác (kể cả tab ẩn) nhận số đếm qua kênh
      await sleep((r.status === 429 ? (r.retryAfter ?? 60) : 60) * 1000, stop.signal);
    }
    bc.close();
  }).catch(() => { /* AbortError khi tab bị ẩn trước lúc nhận khóa: bình thường */ });
}
```

Phương án dự phòng không có Web Locks: bầu chọn bằng `localStorage` (tab đại diện ghi `ew.poll.leader = {tabId, ts}` mỗi 20 s; tab nào thấy `ts` cũ hơn 45 s thì nhận vai trò) + `BroadcastChannel` để phát số đếm. [chưa kiểm]

---

## 6. Rate limit

Giới hạn đặt ở Gateway (`src/Gateway/EnviroWatch.Gateway/RateLimiting/RateLimitSetup.cs`), cửa sổ **trượt 60 giây** chia 6 đoạn, không xếp hàng (vượt là `429` ngay).
Số liệu dưới đây đọc từ biến môi trường của container `envirowatch-gateway` đang chạy ngày 2026-11-08 và trùng với `appsettings.json`.

### 6.1 Bảng policy

| Policy | Áp cho | Tính theo | Mặc định (yêu cầu / phút) | Ghi chú |
|---|---|---|---|---|
| **flood** (lớp 1) | **Mọi** request, kể cả `OPTIONS` preflight, trước cả xác thực | **IP** | **1500** | Luôn lớn hơn mọi hạn mức khác |
| `auth-strict` | R7 register, R8 login, **R13 đổi mật khẩu** | **IP** | **20** | Lưu ý R13 tính theo IP chứ không theo người dùng |
| `auth-token` | R9 refresh, R10 logout | **IP** | **30** | |
| `data` | R1–R6, R11 | Có JWT hợp lệ → theo **người dùng** (`sub`): **600**. Ẩn danh → theo **IP**: **240**. (API key → theo khóa: 1200 — không dùng từ trình duyệt) | 240 / 600 / 1200 | Gửi token *làm tăng* hạn mức; đây là lý do nên gửi Bearer khi đã đăng nhập |
| `account` | R12, R14–R25 | **Người dùng** (`sub`) | **120** | Dùng chung cho mọi tab của người đó và cho cả hộp thư thông báo |
| (introspect API key) | nội bộ | IP | 20 | Không liên quan Vue |

Phần "theo IP": IPv6 gộp theo /64. Ở dev, mọi client từ máy host Docker Desktop thường chung một IP (`172.18.0.x`) → chung các phân vùng IP; phòng lab sau NAT cũng vậy
(đây là lý do hạn mức mặc định cao hơn đề xuất ban đầu). Hệ quả khi phát triển: **`auth-strict` = 20/phút cho cả máy**, chạy test tự động đăng nhập liên tục có thể tự chặn mình.

### 6.2 Phản hồi `429` của Gateway **[đã kiểm]**

```
HTTP/1.1 429 Too Many Requests
Content-Type: application/problem+json
Access-Control-Allow-Origin: http://localhost:5173
Access-Control-Expose-Headers: Retry-After,X-Request-Id
Cache-Control: no-store
Retry-After: 60
X-Request-Id: eca5bf84b49e4e7db12097e1a13805ad

{"type":"https://envirowatch.local/problems/too-many-requests","title":"Too many requests","status":429,"detail":"Too many requests. Wait for the number of seconds in the Retry-After header before trying again.","traceId":"eca5bf84b49e4e7db12097e1a13805ad"}
```

Lần kiểm: gửi liên tiếp `POST /auth/login` với thân rác (mỗi lần `400`) → xuất hiện `429`. Lần đo sạch (sau 62 giây không gửi gì): **20 yêu cầu đầu qua, yêu cầu thứ 21 → `429`** — khớp hạn mức 20 của `auth-strict`. **Sau thêm 62 giây thì qua lại** (`400`).

**`Retry-After` luôn bằng độ dài cả cửa sổ: 60 giây** (ở mọi policy của Gateway), vì cửa sổ trượt chỉ trả hạn mức sau khi *cả* cửa sổ đã trôi qua nếu yêu cầu dồn trong một đoạn — chờ đúng số này là chắc chắn qua.
Riêng `too-many-attempts` (throttle đăng nhập, §2.5) có `Retry-After` từ 60 tới 900 giây.

### 6.3 UI nên làm gì khi `429`

1. **Đọc `Retry-After`** từ header (đã được CORS expose). Nếu thiếu / không phải số, dùng 60.
2. **Hiển thị đếm ngược** gần chỗ người dùng vừa thao tác ("Quá nhiều yêu cầu — thử lại sau 42 giây"), khóa nút liên quan; **không** hiện lỗi chung chung và **không** tự thử lại im lặng.
3. **Không thử lại tự động** các thao tác ghi (POST / PUT / DELETE). Thao tác đọc (thăm dò, tải dữ liệu) có thể tự tiếp tục *sau* khi hết `Retry-After`, với jitter ngẫu nhiên vài giây.
4. Nhớ trạng thái "bị chặn tới lúc T" trong **bộ nhớ chung** của các tab (ví dụ `localStorage` `ew.blockedUntil.<policy>`) — hạn mức `account` tính theo người dùng nên một tab bị chặn nghĩa là mọi tab bị chặn.
5. Phân biệt `type`: `too-many-requests` (Gateway) và `too-many-attempts` (throttle đăng nhập theo email; thông báo "Sai mật khẩu quá nhiều lần, thử lại sau N giây") — xem §2.5.
6. `429` trên route công khai ẩn danh (240 / phút / IP) → gợi ý đăng nhập để được hạn mức cao hơn là **không** phải là thông báo phù hợp cho mọi trường hợp; chỉ nên đếm ngược.

Ngân sách tham khảo cho một dashboard: mỗi lần mở trang vùng gọi `current` + `history` + (tùy) `map` ≈ 3 yêu cầu; làm mới mỗi 60 giây ≈ 3/phút/tab — rất xa 240 / 600.
Ingestion cập nhật mỗi 15 phút, nên **không cần làm mới dữ liệu môi trường nhanh hơn 60 giây**.

---

## 7. Dữ liệu dùng chung

### 7.1 28 vùng (nguồn: `RegionCatalog` trong `EnviroWatch.Contracts`)

Slug **phân biệt hoa thường và đông cứng** (Guid cũng vậy — nhưng Vue chỉ cần slug). Danh sách này ổn định; vẫn nên lấy từ R1 lúc chạy thay vì cứng hóa trong bundle.
Thêm vùng là thay đổi Contracts, phải báo cả nhóm.

| STT | Slug | Tên | Quốc gia |
|---|---|---|---|
| 01 | `hanoi` | Hanoi | Vietnam |
| 02 | `hcmc` | Ho Chi Minh City | Vietnam |
| 03 | `danang` | Da Nang | Vietnam |
| 04 | `haiphong` | Hai Phong | Vietnam |
| 05 | `cantho` | Can Tho | Vietnam |
| 06 | `hue` | Hue | Vietnam |
| 07 | `nhatrang` | Nha Trang | Vietnam |
| 08 | `dalat` | Da Lat | Vietnam |
| 09 | `halong` | Ha Long | Vietnam |
| 10 | `vungtau` | Vung Tau | Vietnam |
| 11 | `quynhon` | Quy Nhon | Vietnam |
| 12 | `bmt` | Buon Ma Thuot | Vietnam |
| 13 | `vinh` | Vinh | Vietnam |
| 14 | `bangkok` | Bangkok | Thailand |
| 15 | `jakarta` | Jakarta | Indonesia |
| 16 | `manila` | Manila | Philippines |
| 17 | `kl` | Kuala Lumpur | Malaysia |
| 18 | `sg` | Singapore | Singapore |
| 19 | `pp` | Phnom Penh | Cambodia |
| 20 | `yangon` | Yangon | Myanmar |
| 21 | `hk` | Hong Kong | China |
| 22 | `taipei` | Taipei | Taiwan |
| 23 | `tokyo` | Tokyo | Japan |
| 24 | `seoul` | Seoul | South Korea |
| 25 | `beijing` | Beijing | China |
| 26 | `delhi` | Delhi | India |
| 27 | `lahore` | Lahore | Pakistan |
| 28 | `dhaka` | Dhaka | Bangladesh |

Đã kiểm: R1 trả đúng 28 vùng, thứ tự trên.

### 7.2 13 metric và đơn vị (nguồn: `EnviroMetrics`, `MetricUnits`, đối chiếu với R2 trả về)

Thứ tự dưới đây là thứ tự cố định trong `current` (R3).

| Thứ tự | `metric` | Nhãn (R2) | Đơn vị | Số lẻ hiển thị | Nhóm |
|---|---|---|---|---|---|
| 1 | `aqi` | Air Quality Index (US) | **`""`** (không đơn vị) | 0 | air |
| 2 | `pm25` | PM2.5 | µg/m³ | 1 | air |
| 3 | `pm10` | PM10 | µg/m³ | 1 | air |
| 4 | `co` | Carbon monoxide (CO) | µg/m³ | 0 | air |
| 5 | `no2` | Nitrogen dioxide (NO₂) | µg/m³ | 1 | air |
| 6 | `so2` | Sulphur dioxide (SO₂) | µg/m³ | 1 | air |
| 7 | `o3` | Ozone (O₃) | µg/m³ | 1 | air |
| 8 | `temperature` | Temperature | °C | 1 | weather |
| 9 | `humidity` | Relative humidity | % | 0 | weather |
| 10 | `uv` | UV index | **`""`** (không đơn vị) | 1 | weather |
| 11 | `rainfall` | Rainfall | mm | 1 | weather |
| 12 | `wind` | Wind speed | km/h | 1 | weather |
| 13 | `noise` | Noise level | dB | 0 | noise |

- **`aqi` và `uv` có `unit` là chuỗi rỗng `""`** (không phải `null`, không phải thiếu). Code ghép "`${value} ${unit}`" sẽ để lại khoảng trắng thừa — kiểm `unit !== ''`.
- Dấu micro là `µ` (U+00B5); phông chữ phải hỗ trợ `µg/m³`.
- `rainfall` trong `history` là **xấp xỉ mm/giờ trung bình** của bucket, **không phải tổng lượng mưa** (R2 có `note`). Nhãn biểu đồ nên ghi rõ.
- `standard` / `illustrative` (R2): AQI / PM2.5 / PM10 theo US EPA, NO₂ / SO₂ / O₃ theo European AQI theo giờ, UV theo WHO; CO, nhiệt độ, độ ẩm, mưa, gió, tiếng ồn là **dải minh họa tự đặt** (`illustrative: true`) — UI nên có chú thích.
- Màu và nhãn dải (`bands[].color`, `category.color`) do server cấp; dùng nguyên, đừng tự đặt màu mức độ. Kiểm tương phản chữ trên các màu này (`#2e7d32`, `#b78900`, `#e65100`, `#c62828`, `#6a1b9a`, `#4e342e`; "No data" `#9e9e9e`) khi làm giao diện sáng/tối. [chưa kiểm]

### 7.3 Dữ liệu mô phỏng cần gắn nhãn

`windDirection` (R5, `simulated: true`) và toàn bộ `fires` (R6, `simulated: true`, `source: "simulated-firms"`) là dữ liệu **mô phỏng** — không phải đo đạc thật. Giao diện phải ghi rõ.
`activeAlerts` (R5) hiện `null` ("chưa có số"), không phải 0.

---

## 8. Giới hạn đã biết ảnh hưởng tới UI

| Giới hạn | Tác động và cách xử lý trong UI |
|---|---|
| **Token đã thu hồi còn dùng được tối đa ~15′30″ với dữ liệu của chính mình** | Gateway và Notification không có cơ sở dữ liệu của Identity, nên token bị thu hồi (đổi mật khẩu / đổi vai trò / vô hiệu hóa) vẫn qua được ở route công khai và **route thông báo** tới khi hết hạn (≤ 15 phút + 30 giây skew; đo được 931,6 giây sau `iat`). Mọi route Identity cần đăng nhập thì `/me` kiểm lại và trả `401` ngay. **[đã kiểm]** token vừa bị thu hồi do đổi mật khẩu: `/api/identity/me` → `401`, `/api/notifications/unread-count` → `200`. UI: sau đổi mật khẩu / bị khóa, xóa phiên ở phía client ngay lập tức, đừng dựa vào `401` từ route thông báo |
| **Không có push** | Thông báo mới chỉ xuất hiện khi Vue thăm dò (§5.4). Độ trễ hiển thị = chu kỳ thăm dò (≤ 60 giây) + độ trễ pipeline |
| **Thông báo có thể trễ** | Chuỗi Ingestion (15 phút/chu kỳ) → Alert → Notification → bạn. Số đo mới nhất có thể đã cũ tới ~15 phút. Đồng bộ subscription ≈ 2–5 giây (§4.2). Không hứa "thời gian thực" |
| **`stale` và chế độ Live chưa kiểm trên dữ liệu thật** | `stale: true` khi số đo cũ hơn 30 phút. Trong lần kiểm này ingestion tắt nên **cả 13 metric đều `stale: true`** (số đo ngày 2026-11-07) **[đã kiểm]** — UI phải có trạng thái "dữ liệu cũ" đáng tin. Chế độ `Live` (Open-Meteo, WAQI) chưa được kiểm với dữ liệu thật qua frontend; mặc định là `Simulated` (`source: "simulated"`). Nhãn `source` có thể là `simulated`, `simulated-fallback`, `simulated-noise`, tên nguồn thật... — hiển thị như chuỗi, đừng cứng hóa |
| **N4: ~51 ms khi client ghi header và body hai lần TCP** | Đo với client tự viết: yêu cầu có thân chậm ~51 ms khi header và body đến thành hai lần ghi TCP, ~7 ms khi gộp một lần (cả khi gọi thẳng cổng 5003). Chưa rõ nguyên nhân. **Nhóm Vue cần xác nhận bằng trình duyệt thật** (đo thời gian `POST` thật trong DevTools Network) và báo lại; xem §9 |
| **Chưa xác minh email** | Ai cũng đăng ký được địa chỉ của người khác. Đừng viết giao diện ngụ ý rằng email đã được xác nhận. Trong dev không có mail nào rời máy (MailHog) |
| **Đăng ký trùng trả `409 email-taken`** | Dò được email nào đã đăng ký — chấp nhận ở bản này; UI chỉ nói "email đã được dùng" |
| **Thông báo bằng tiếng Anh, giờ UTC** | Nội dung `title`/`body`/`advice` không dịch được ở client; nếu cần tiếng Việt, hiển thị từ `rule.code` + `conditions` (có số liệu có cấu trúc) thay vì `body` |
| **Dữ liệu mô phỏng** | `windDirection`, `fires` (§7.3) |
| **HS256 khóa chung, HTTP thuần ở dev** | Không ảnh hưởng UI dev; production cần HTTPS + HSTS (không thuộc phạm vi Vue) |
| **Chia sẻ IP ở dev** | `auth-strict` 20 / phút cho cả máy (§6.1) |
| **Hộp thư thông báo phát triển theo thời gian** | Chưa có retention (TODO Phase 3): danh sách có thể dài; luôn dùng phân trang con trỏ, không tải hết |

---

## 9. Danh sách kiểm (checklist) cho nhóm Vue

Đánh dấu khi đã xác nhận **bằng trình duyệt thật** (không phải `curl`). Báo kết quả cho backend, đặc biệt các mục có dấu ⚠.

### CORS
- [ ] ⚠ Preflight `OPTIONS` cho `POST /api/identity/auth/login` (có `Content-Type: application/json`) → `204` có `Access-Control-Allow-Origin: http://localhost:5173`.
- [ ] ⚠ Preflight cho `GET` có `Authorization` (ví dụ `GET /api/identity/me`) và `PUT`/`PATCH`/`DELETE` có `Authorization` + `Content-Type`.
- [ ] Đọc được `Retry-After` và `X-Request-Id` bằng JS (`res.headers.get(...)`) ở phản hồi `429`/`401` (header expose).
- [ ] Origin khác `localhost:5173` (ví dụ mở Vite ở cổng `5174`) → bị trình duyệt chặn: xác nhận để biết cấu hình `GATEWAY_CORS_ORIGIN` phải khớp cổng thật.
- [ ] Không có yêu cầu nào gửi header ngoài `Authorization`, `Content-Type`, `X-Request-Id`; không có `credentials: 'include'`; không có `X-Api-Key`.

### Xác thực và làm mới token
- [ ] ⚠ **Hai tab, cùng lúc, token sắp hết hạn**: chỉ **một** lời gọi `/auth/refresh` được gửi (xem Network của cả hai tab); không tab nào bị đăng xuất.
- [ ] Đóng tab đang giữ khóa Web Locks giữa chừng làm mới → tab còn lại vẫn làm mới được và không bị đăng xuất.
- [ ] Mở tab mới khi access token đã hết hạn nhưng refresh token còn: tự làm mới, không về `/login`.
- [ ] ⚠ **Token hết hạn giữa chừng** (đợi > 15 phút 30 giây, hoặc sửa tay `exp` trong storage): `401` → làm mới → thử lại **đúng một lần** → thành công; nếu refresh token cũng hỏng → về `/login`, **không** lặp vô hạn.
- [ ] Đăng xuất ở tab A → tab B về `/login` (qua `storage`/BroadcastChannel); `refreshToken` cũ gọi lại → `401`.
- [ ] Đổi mật khẩu → UI xóa phiên và về `/login`; tab khác cũng vậy.
- [ ] Dùng lại refresh token cũ (thử bằng tay) → toàn phiên bị thu hồi; UI xử lý đẹp, không treo.
- [ ] Phương án dự phòng khi `navigator.locks` không tồn tại (tắt giả lập) hoạt động và không đăng xuất người dùng trong luồng bình thường.
- [ ] Vai trò đổi giữa phiên: menu admin / developer xuất hiện đúng sau khi làm mới token.
- [ ] Tài khoản bị vô hiệu hóa: đăng nhập → thông báo `account-disabled`; phiên đang mở → về `/login`.

### Rate limit
- [ ] ⚠ `429` `too-many-requests`: đếm ngược theo `Retry-After`, nút bị khóa, không tự thử lại ghi.
- [ ] `429` `too-many-attempts` khi đăng nhập sai 5 lần: thông báo khác với `too-many-requests`.
- [ ] Nhiều tab: một tab bị chặn thì các tab khác cũng không tiếp tục gọi dồn.
- [ ] Thăm dò `unread-count`: dừng khi tab ẩn, chỉ một tab thăm dò, tôn trọng `Retry-After`.

### Dữ liệu
- [ ] Tất cả route trả đúng cho slug; `Hanoi` (hoa) và `nowhere` hiện lỗi đúng loại (`invalid-region` vs `region-not-found`).
- [ ] `unit === ''` (`aqi`, `uv`) không in khoảng trắng thừa; `µg/m³` hiển thị đúng.
- [ ] Trạng thái `stale: true` rõ ràng; `value`/`category` `null` không làm hỏng UI.
- [ ] `history` có thể rỗng hoặc có khoảng trống (bucket rỗng bị bỏ): biểu đồ không vỡ.
- [ ] Nhãn "simulated" cho hướng gió và điểm cháy.
- [ ] `Date` parse đúng các định dạng thời gian của §3.5 trên Chrome, Firefox, **Safari**.

### Thông báo
- [ ] Phân trang con trỏ: tải thêm dùng đúng `nextCursor`, dừng khi `null`.
- [ ] `read` gọi trùng không gây lỗi; `read-all` truyền `upTo` là id mới nhất đang hiển thị; thông báo mới đến sau không bị đánh dấu.
- [ ] `404 notification-not-found` → làm mới danh sách, không hiện lỗi hệ thống.
- [ ] Không có `v-html` ở `title`/`body`/`advice`; `body` xuống dòng đúng.
- [ ] Sau khi lưu subscription, thông báo "có hiệu lực sau vài giây"; hủy đăng ký rồi nhận cảnh báo không tạo thông báo.

### Hiệu năng
- [ ] ⚠ **N4**: đo trong DevTools thời gian `POST /api/identity/auth/login` và `POST /api/notifications/read-all` với trình duyệt thật; nếu thấy chênh lệch ~40–50 ms so với `GET` cùng cổng, báo lại (kèm trình duyệt + phiên bản).

---

## 10. Chạy local để phát triển UI

### 10.1 Khởi động

```bash
cp .env.example .env     # sửa .env theo máy bạn. KHÔNG commit .env. Không dán nội dung .env vào chat / issue / PR.
docker compose up -d --build
curl http://localhost:5000/health        # Gateway
```

`.env.example` liệt kê **tên** các biến. Mỗi người **tự sinh khóa riêng** cho `.env` của mình — không dùng chung khóa, không dùng khóa của người khác, không bao giờ để khóa thật trong tài liệu / mã / lịch sử git:

| Biến | Việc cần làm |
|---|---|
| `JWT_SIGNING_KEY` | Bí mật. Base64 của ≥ 32 byte ngẫu nhiên. Sinh theo hướng dẫn trong `.env.example` (`openssl rand -base64 48` hoặc lệnh PowerShell đã ghi sẵn ở đó). Rỗng / placeholder → service từ chối khởi động; riêng Notification rỗng thì API đọc thông báo tắt (404) nhưng email vẫn chạy |
| `INTERNAL_API_KEY` | Bí mật, khác `JWT_SIGNING_KEY`. Chỉ cần cho API key (Tầng 2); để rỗng thì UI không bị ảnh hưởng (Vue không dùng API key) |
| `GATEWAY_CORS_ORIGIN` | Mặc định (compose) `http://localhost:5173`; đổi nếu Vite chạy cổng khác |
| `WAQI_API_KEY` | Bí mật, **tùy chọn**, chỉ cho chế độ `Live`. Dùng token WAQI **của chính bạn** (đăng ký miễn phí) nếu cần; để rỗng thì bỏ qua WAQI |
| `INGESTION_MODE` | `Simulated` (mặc định, không gọi mạng) hoặc `Live` |
| `GATEWAY_RATE_*` | Chỉ nâng tạm khi test; đặt biến trong shell của lệnh `docker compose up`, không sửa `.env` |

Cổng host: Gateway 5000, MailHog UI 8025, RabbitMQ UI 15672 (`guest`/`guest`). Cổng 5001/5002/5003 chỉ để backend gỡ lỗi; Vue **không** dùng.

Muốn có **dữ liệu môi trường không cũ** (`stale: false`) cần chạy cả `ingestion-worker` (chu kỳ 15 phút, 364 số đo / chu kỳ ở chế độ Simulated) cùng `environmental-api`. Chưa kiểm trong lần viết này (khi viết, ingestion tắt nên `stale: true`) **[chưa kiểm]**.
Chỉ cần dựng riêng phần phục vụ UI: `postgres rabbitmq mailhog identity-api environmental-api notification-worker gateway` (thêm `ingestion-worker alert-worker` nếu muốn dữ liệu và cảnh báo tự sinh).

### 10.2 Tài khoản thử

Không có tài khoản dựng sẵn. **Tự đăng ký** (qua UI hoặc `curl`) bằng email dạng `ten@test.invalid` (tên miền `.invalid` không bao giờ gửi mail đi đâu — an toàn), mật khẩu ≥ 15 ký tự:

```bash
curl -s -X POST http://localhost:5000/api/identity/auth/register -H 'Content-Type: application/json' \
  -d '{"email":"ban@test.invalid","password":"<mật-khẩu-≥-15-ký-tự-của-bạn>","displayName":"Ten Ban"}'
```

Mỗi người dùng tài khoản của riêng mình. Mật khẩu thử không cần giống ai và không được dùng lại mật khẩu thật.

### 10.3 Cấp vai trò `developer` / `admin` để thử các màn hình đó

- **`developer`**: dùng tài khoản `admin` gọi `PUT /api/identity/admin/users/{id}/role` thân `{"role":"developer"}` (R21), hoặc để backend làm. **[đã kiểm]**
- **`admin` đầu tiên**: không cấp được qua API. Người đó đăng ký bình thường, rồi trên máy host chạy:

  ```bash
  docker compose run --rm --no-deps identity-api --grant-admin ban@test.invalid
  ```

  (gỡ: `--revoke-admin`). Output chỉ có email đã che. **[đã kiểm]** — nhớ **đăng nhập lại** để token mang vai trò mới (§2.6).

### 10.4 Lấy dữ liệu mẫu cho thông báo (`publish-event`)

Thông báo chỉ sinh khi có cảnh báo **và** bạn đang đăng ký vùng đó. Không cần chờ Ingestion — publish tay một sự kiện qua RabbitMQ Management API:

1. Đăng nhập, đăng ký vùng: `PUT /api/identity/me/subscriptions/danang` (thân `{}` = mọi luật, mức `warning` trở lên); chờ ~5–10 giây.
2. Publish (Node ≥ 18, không cần cài gói; mặc định dùng `guest`/`guest` cho RabbitMQ, không đọc `.env`):

```bash
node tools/publish-event.mjs alert     --region danang --rule aqi-unhealthy   --value 162 --threshold 151 --timestamp 2026-11-08T10:00:00Z
node tools/publish-event.mjs composite --region danang --rule respiratory-risk --cond aqi:162:101 --cond humidity:92:85 --timestamp 2026-11-08T10:05:00Z
```

3. Sau vài giây `GET /api/notifications` có thông báo mới; email (nếu có) xem ở MailHog http://localhost:8025.

Lưu ý khi lặp lại thử nghiệm:

- Khóa chống trùng là **(luật, vùng, `--timestamp`)**: gửi lại **cùng** timestamp thì **không** sinh thông báo mới. Đổi `--timestamp` để thêm một cái (thông báo trong ứng dụng vẫn tạo; **email** bị cooldown 60 phút nên có thể `suppressed`).
- Chỉ dùng `alert` / `composite`; **đừng** dùng `measurement` khi `environmental-api` đang tắt (số đo tay tích thành backlog ở queue bền).
- Lệnh có `--dry-run` để chỉ in envelope.

### 10.5 Dọn dữ liệu thử

Dữ liệu thử nằm trong volume Postgres của chính máy bạn (mỗi người một volume). Ghi nhớ tên email `@test.invalid` để dọn bằng `DELETE` có điều kiện (chỉ các email đó) khi cần;
`docker compose down -v` xóa **toàn bộ** dữ liệu cục bộ — chỉ dùng khi chắc chắn. Không dọn bằng cách purge hàng đợi RabbitMQ mà không hỏi (thông điệp trong `…_error` chứa email).

---

## Phụ lục A — Mã lỗi (`type` sau `/problems/`)

| Mã | HTTP | Nguồn | Khi nào |
|---|---|---|---|
| `invalid-request` | 400 | Gateway / Notification | Request không đọc được; `read-all` thiếu thân hợp lệ |
| `ambiguous-credentials` | 400 | Gateway | Gửi cả Bearer và `X-Api-Key` |
| `invalid-credential-headers` | 400 | Gateway | Nhiều `X-Api-Key` |
| `invalid-body` | 400 | Identity | Thân không phải JSON object ≤ 16 KB đúng kiểu |
| `invalid-email` / `invalid-password` / `invalid-display-name` | 400 | Identity | §2.4 |
| `invalid-current-password` | 400 | Identity | Mật khẩu hiện tại sai khi đổi mật khẩu |
| `invalid-region` | 400 | Identity / Environmental | Mã vùng sai dạng (hoa, ký tự lạ) |
| `invalid-severity` | 400 | Identity | `minSeverity` không phải `warning`/`critical` |
| `invalid-rules` | 400 | Identity | `rules` rỗng, trùng, mã lạ |
| `ineffective-subscription` | 400 | Identity | Không luật nào đạt `minSeverity` |
| `invalid-reason` / `invalid-role` / `invalid-query` / `invalid-api-key-name` | 400 | Identity | Tham số admin / API key |
| `invalid-metric` / `invalid-hours` | 400 | Environmental | R4 |
| `invalid-limit` / `invalid-cursor` / `invalid-unread` | 400 | Notification | R22 |
| `unauthorized` | 401 | Gateway / Identity / Notification | Thiếu / sai / hết hạn token, hoặc token đã thu hồi (Identity) |
| `credential-not-accepted` / `invalid-api-key` | 401 | Gateway | Dùng `X-Api-Key` sai chỗ / sai khóa |
| `invalid-credentials` | 401 | Identity | Đăng nhập sai (email hoặc mật khẩu) |
| `invalid-refresh-token` | 401 | Identity | Refresh token sai / hết hạn / đã thu hồi / dùng lại |
| `forbidden` | 403 | Gateway / Identity | Sai vai trò |
| `account-disabled` | 403 | Identity | Tài khoản bị vô hiệu hóa |
| `not-found` | 404 | Gateway | Đường / method không khai báo |
| `region-not-found` / `user-not-found` / `subscription-not-found` / `api-key-not-found` / `notification-not-found` | 404 | các service | Không có đối tượng (hoặc không phải của bạn) |
| `email-taken` | 409 | Identity | Email đã đăng ký |
| `subscription-limit-reached` / `api-key-limit-reached` | 409 | Identity | Vượt 10 vùng / 5 khóa |
| `cannot-modify-self` / `cannot-modify-admin` | 409 | Identity | Admin tự sửa mình / sửa admin khác |
| `payload-too-large` | 413 | Gateway / Notification | Gateway > 32 KB; `read-all` > 4 KB |
| `too-many-requests` | 429 | Gateway | Hạn mức (§6) |
| `too-many-attempts` | 429 | Identity | Throttle đăng nhập / quá tải băm mật khẩu |
| `upstream-unavailable` / `upstream-timeout` / `service-unavailable` | 502 / 504 / 503 | Gateway | Service phía sau không sẵn sàng |
| `internal` | 500 | Identity | Lỗi không lường trước (không lộ chi tiết) |

## Phụ lục B — Bản ghi kiểm (2026-11-08)

Stack: các container có sẵn của repo (không build mới), chế độ ingestion tắt, `docker compose up -d --no-build --no-deps` cho `rabbitmq mailhog identity-api environmental-api notification-worker gateway`.
Dữ liệu thử: ba tài khoản `@test.invalid`, hai cảnh báo đơn + một tổ hợp qua `tools/publish-event.mjs`, một khóa API. Tất cả đã dọn bằng `DELETE` có điều kiện; số dòng các bảng của bốn database trở về đúng baseline
(`identity_db` 0 user; `notification_db` 0 thông báo, 3 dòng seed `enabled=false` như cũ; `alert_db` 3 / 3 / 364; `environmental_db` 3276 dòng, mới nhất 2026-11-07 13:53:21). Hàng đợi RabbitMQ không có backlog
(`notification-alerts_error` có 1 thông điệp từ trước, không đụng tới). Các container tạm bật được dừng lại như trạng thái ban đầu. Ổ C còn 6,5 GB suốt lần kiểm (> 5 GB).

**Kiểm lại sau khi viết:** toàn bộ các ví dụ **[đã kiểm]** được chạy lại bằng một kịch bản tự động (tài khoản `@test.invalid` mới, cùng cách dọn) — **163 kiểm tra PASS, 0 FAIL**; riêng `429` của Gateway được đo lại từ cửa sổ sạch
(yêu cầu thứ 21). Bảng §3.1 được đối chiếu bằng chương trình với `ReverseProxy:Routes` của `appsettings.json`: 25 / 25 route, trùng method, đường dẫn, policy rate limit, kiểu xác thực và vai trò.
Bảng §7.1 (28 vùng) và §7.2 (13 metric, đơn vị, số lẻ) được đối chiếu bằng chương trình với `RegionCatalog.cs` và `MetricUnits.cs`: trùng từng dòng.

Đã gọi thật: đăng ký, đăng nhập, `me` GET/PATCH, làm mới, dùng lại token (thu hồi cả họ), làm mới song song cùng token (một `200`, một `401`, token thắng cũng chết), đổi mật khẩu (+ hiệu lực với token cũ),
throttle 5 lần sai → `429` `Retry-After: 60`, `429` của Gateway (yêu cầu thứ 20, reset sau 62 s), vô hiệu hóa / bật lại người dùng, cấp `admin` bằng dòng lệnh (+ token cũ vẫn `403`), đổi vai trò `developer`,
tạo / liệt kê / thu hồi API key (hai lần thu hồi đều `204`), `admin/users` + lỗi, subscription PUT tạo / cập nhật / lỗi (`invalid-region`, `region-not-found`, `ineffective-subscription`, `invalid-body`) / GET / DELETE ×2,
`alert-rules`, thông báo (list limit/cursor/unread, `unread-count`, `read` ×2, `read-all`, các lỗi `invalid-*` và `404`), xác nhận không tạo thông báo khi chưa đăng ký và không backfill khi đăng ký lại,
6 route Environmental + 5 ca lỗi, preflight CORS (origin đúng / sai), token sai trên route công khai, `X-Api-Key` sai chỗ, thân 40 KB (`413`), đường lạ, token đã thu hồi gọi `/notifications` (`200`).

**Chưa gọi thật** (đánh dấu **[theo mã]**): `502/503/504` của Gateway; `409 subscription-limit-reached`, `409 api-key-limit-reached`; `400 invalid-display-name` trên `PATCH /me`; `400 invalid-reason`;
nhánh `value: null` của `current` và `No data` của `map`; `413` của `read-all`; hành vi trên trình duyệt thật (CORS, Web Locks, parse ngày ở Safari / Firefox, N4).
