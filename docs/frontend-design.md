# EnviroWatch — Thiết kế Frontend Vue 3 + Vite

Ngày viết: 2026-11-09. Trạng thái: **đã duyệt (quyết định ở §10, "Đã chốt")**; Bước 2a xong (§12), Bước 2b-1 xong (§13), Bước 2b-2 xong (§14), Bước 3a xong (§15), Bước 3b xong (§16, B12 và B10 đã làm lại ở §16.11), Bước 3c xong (§17; lỗi §17.5 đã sửa ở §17.10), chờ duyệt.
Nguồn sự thật về API: `docs/frontend-handoff.md`; tài liệu này không lặp lại hợp đồng API, chỉ dẫn chiếu theo số route (R1–R25) và số mục.

| Nhãn | Nghĩa |
|---|---|
| **[đo]** | Đo hoặc tra thật ngày 2026-11-09 (máy dev, npm registry, Docker Hub, trang chính sách OSM) |
| **[handoff]** | Đã kiểm thật khi viết handoff (2026-11-08) |
| **[theo tài liệu]** | Chỉ đọc từ tài liệu / mã, chưa chạy |
| **[chưa kiểm]** | Suy luận hoặc trí nhớ; phải xác nhận ở Bước 2 / 3 |

---

## 0. Kết quả Bước 0

### 0.1 Máy dev **[đo]**

| Hạng mục | Giá trị | Ghi chú |
|---|---|---|
| Node / npm | **24.16.0** / **11.13.0** | Đủ cho mọi package đề xuất (jsdom 30 đòi `^24.15` trở lên) |
| Ổ C còn trống | **6,3 GB** | Sàn 5 GB (quy tắc 11) ⇒ **chỉ còn 1,3 GB để dùng** (xem §7.4) |
| Trình duyệt có sẵn | Edge 156 / 157, Chrome 156 | Dùng cho e2e, khỏi tải trình duyệt của Playwright (§2.5) |
| Trình duyệt Playwright | Chưa có | Không cài (quy tắc 1, 3) |
| Image `node`, `nginx` | Chưa có trên máy | Phải kéo ở Bước 3a |

### 0.2 Đề bài / proposal

**Không có trong repo.** Không tìm thấy file đề bài, template môn hay proposal (`docs/` chỉ có 4 file `.docx` tự viết). Yêu cầu dưới đây lấy **gián tiếp** từ:
`docs/EnviroWatch_02_Hien_trang_va_con_thieu.docx` (§1.1 trải nghiệm người dùng, §3.4 danh sách màn hình), `docs/identity-api-design.md` §1.1 và §2.3 (các chỗ trích proposal), `docs/gateway-design.md`.
Tài liệu `.docx` số 02 lập ngày 05/11, trước khi các service xong, nên một phần đã cũ. Xem câu hỏi Q1.

### 0.3 Đã đọc

`CLAUDE.md`, `docs/frontend-handoff.md` (toàn bộ), `prototype/` (`public/index.html`, `public/map.html`, `README.md`, đầu `metrics.js` và `alerts.js`), bốn file `.docx` (tìm theo từ khóa, đọc kỹ số 02).
`docs/gateway-design.md`, `docs/identity-api-design.md`, `docs/notification-api-design.md`: **chỉ đọc các phần liên quan frontend** (CORS, token, refresh, ngân sách thăm dò, N4, các dòng nhắc tới Vue / proposal), không đọc từng dòng.

### 0.4 Tái dùng từ prototype

Prototype là **tài liệu tham khảo về giao diện**, không phải mã để chép (quy tắc 10).

| Tái dùng | Nguồn | Cách dùng |
|---|---|---|
| Bộ biến màu giao diện (`--ink`, `--muted`, `--line`, `--bg`, `#1f3864` cho header) | `index.html:9-10` | `styles/tokens.css` |
| Bố cục thẻ metric: viền trái theo màu mức, giá trị to, đơn vị nhỏ, nhãn mức, nguồn | `index.html:25-33, 98-107` | `MetricCard.vue`, lấy dữ liệu từ R3 |
| Nhóm thẻ theo `groups` (air / weather / noise) | `index.html:127-130` | R2 đã trả `groups` |
| Bố cục bản đồ: thanh bên xếp hạng + bản đồ; lưới `300px 1fr`, gập ở 820px | `map.html:21-22` | `MapView.vue` |
| Cấu hình Leaflet: tâm `[15.5, 108]`, zoom 4, `maxZoom` 12, `worldCopyJump`, ghi công OSM | `map.html:112-119` | `RegionMap.vue` (đổi URL tile, §6.5) |
| Ba lớp bật / tắt: trạm AQI, điểm cháy, hướng gió | `map.html:133-165` | Dùng lại ý tưởng, viết lại bằng nút thật có `aria-pressed` |
| Mũi tên gió: xoay `+180°` vì hướng khí tượng là hướng gió **đến từ** | `map.html:219-226` | Giữ công thức, có nhãn "simulated" |
| Xếp hạng: lọc `aqi != null`, sắp giảm dần | `map.html:194-195` | `RankingList.vue` |
| Ý tưởng `spark()` | `index.html:91-96` | Không dùng (§1.3) |

**Không tái dùng, có lý do:**

| Mục | Lý do |
|---|---|
| Mọi template `innerHTML` / `L.divIcon({html: '...'})` ghép chuỗi từ dữ liệu server (`renderCard`, `popupHtml`, `renderRanking`) | Vi phạm §6.2; chuỗi `style="..."` còn bị CSP chặn |
| `BANDS` / `band()` tự tính màu AQI; bảng màu của `map.html` (khác `index.html`) | Server đã trả `category` và `bands` (R2, R3, R5). Client không tự phân loại, để không lệch khỏi `MetricDefinitions` |
| `regions.js`, `alerts.js`, `metrics.js` (dữ liệu và logic) | Đã chuyển sang `RegionCatalog`, `AlertRuleCatalog`, `MetricDefinitions`; client lấy qua R1, R11, R2 |
| `setInterval` 3 s / 5 s | Quá dày so với chu kỳ Ingestion 15 phút và hạn mức (§3.7) |
| Nút kịch bản demo, bảng nguồn dữ liệu, cảnh báo đang hoạt động, nguồn thay thế | Backend không có API (§0.5) |
| Cờ emoji (`FLAGS`) | Windows không có phông cờ emoji nên hiện chữ `VN`, `TH` **[chưa kiểm trên máy này]**; hiện tên quốc gia bằng chữ |

### 0.5 Prototype có mà backend không có API

| Chức năng | Tình trạng backend | Đề xuất |
|---|---|---|
| Cảnh báo **đang hoạt động** theo vùng | Không có route; R5 `activeAlerts` luôn `null` (chờ `AlertResolved`) | Không làm. Hộp thông báo là nơi xem cảnh báo của chính người dùng. Hiện "—" khi `null`, không hiện 0 |
| Nhật ký raised / resolved theo vùng | Nằm trong `alert_db`, không có route | Không làm |
| Bảng nguồn dữ liệu (nguồn nào lỗi) | Không có route. R3 chỉ có `source` từng metric | Chỉ hiện `source` trên thẻ |
| So sánh nguồn thay thế | Contract chỉ mang một giá trị mỗi metric | Không làm |
| Kịch bản demo | Không có route | Thay bằng `tools/publish-event.mjs` khi trình diễn |

Docx 02 §3.4 liệt kê "Danh sách cảnh báo" và "Bảng nguồn dữ liệu" là màn hình cần chuyển. Muốn có phải thêm mã backend, tức ngoài phạm vi việc này (Q1).

---

## 1. Phạm vi

### 1.1 Màn hình

| # | Màn hình | Route Vue | Đăng nhập | API | Mức | Căn cứ |
|---|---|---|---|---|---|---|
| S1 | Bản đồ + xếp hạng 28 vùng; lớp điểm cháy và hướng gió | `/` | Không | R5, R6, R2 | **Bắt buộc** | Docx 02 §1.1, §3.4 |
| S2 | Chi tiết vùng: 13 metric hiện tại + biểu đồ lịch sử | `/regions/:slug` | Không | R3, R4, R2 | **Bắt buộc** | Docx 02 §1.1 |
| S3 | Đăng nhập, đăng ký | `/login`, `/register` | Không | R7, R8 | **Bắt buộc** | Docx 02 §1.1 |
| S4 | Đăng ký nhận cảnh báo | `/subscriptions` | Có | R1, R11, R14, R15 | **Bắt buộc** | Docx 02 §1.1 |
| S5 | Hộp thông báo, huy hiệu chưa đọc ở header | `/notifications` | Có | R22–R25 | **Bắt buộc** | Docx 02 §1.1 |
| S6 | Tài khoản: hồ sơ, đổi mật khẩu, đăng xuất | `/account` | Có | R12, R13, R10 | **Bắt buộc** | Identity §2.1 |
| S7 | API key cho developer (mục trong `/account`) | `/account#api-keys` | `developer`, `admin` | R16, R17 | **Nên** | Proposal qua Identity §1.1 |
| S8 | Quản trị người dùng | `/admin/users` | `admin` | R18–R21 | **Nên, làm cuối** (Q7) | Proposal qua Identity §1.1 |
| S9 | 404, trang lỗi, phiên đã kết thúc | `*` | Không | — | **Bắt buộc** | |

S1 đồng thời là phương án thay thế bản đồ cho người dùng bàn phím / trình đọc màn hình: danh sách xếp hạng là bảng đầy đủ 28 vùng có liên kết (§3.6).

### 1.2 Để sau hoặc không làm

| Mục | Quyết định | Lý do |
|---|---|---|
| Các mục ở §0.5 | Không làm | Không có API |
| Admin quản lý vùng, nguồn, ngưỡng mặc định | Không làm | Identity §1.1: bảng đông cứng |
| Thống kê sử dụng API key | Không làm | Không có mã nào cập nhật `last_used_at` **[đo: tìm trong Identity]**; chưa có đếm ở Gateway |
| Tải CSV, xóa tài khoản | Không làm | Identity §2.3 Tầng 3, chưa có route |
| Liên kết hủy đăng ký trong mail, xác minh email | Ngoài phạm vi | Cần backend |
| Push (WebSocket / SSE), PWA, chế độ tối | Để sau | Backend không có push; chế độ tối phải kiểm lại tương phản |

### 1.3 Lệch so với prototype

Thẻ metric **không có sparkline 24 giờ**. R4 chỉ trả một metric mỗi lần, nên 13 sparkline là 13 yêu cầu (và 13 preflight nếu kèm Bearer) mỗi lần mở một vùng. Thay bằng một biểu đồ có bộ chọn metric. Thay thế: tải sparkline lười khi cuộn tới; để sau nếu cần.

---

## 2. Stack và package

### 2.1 Quyết định

| Mục | Đề xuất | Lý do | Thay thế đã xét |
|---|---|---|---|
| Ngôn ngữ | **TypeScript `strict`** | Hợp đồng API dày; `vue-tsc` bắt lệch kiểu lúc build | JS thuần: mất kiểm tra |
| Công cụ build | **Vite 8** | Yêu cầu dự án | — |
| Router | **vue-router 4.6.4** | Đủ dùng. Runtime 27 package thay vì **71** nếu dùng v5 **[đo]**, vì v5 gộp công cụ build vào `dependencies` | v5: nhiều phụ thuộc, không được gì thêm cho SPA này |
| Trạng thái | **Composable + module TS thuần, không Pinia** (Q5) | Chỉ có 4 trạng thái nhỏ dùng chung (phiên, số chưa đọc, danh mục, khóa rate limit). Lõi xác thực phải là TS không phụ thuộc framework để test hai tab, nên Pinia chỉ là lớp bọc mỏng và kéo thêm `@pinia/testing` | Pinia 4.1.0 (MIT, 2 KB gz): quy ước rõ cho 3 người, có devtools. Đổi sau rất cục bộ vì mọi nơi gọi `useX()` |
| HTTP | **`fetch` + lớp client tự viết** | Interceptor chỉ ~100 dòng và là mã nhạy cảm cần thử đột biến | axios 1.21 (4 phụ thuộc): interceptor có sẵn nhưng không có sẵn logic "một lần duy nhất giữa các tab" |
| Bản đồ | **Leaflet 1.9.4** | Prototype đã dùng; nhỏ; không cần khóa API; BSD-2 | MapLibre GL: nặng, cần WebGL. Chỉ danh sách: rẻ nhất nhưng mất yêu cầu bản đồ (Q6) |
| Biểu đồ | **uPlot 1.6.32** (Q8) | Một loại biểu đồ, tối đa 200 điểm, 0 phụ thuộc, có trục thời gian, dải min–max, ngắt đoạn khi `null` | Bảng dưới |
| CSS | **CSS thuần + biến**, không framework | Ít màn hình; prototype đã có sẵn ngôn ngữ thị giác | Tailwind: thêm công cụ build |
| i18n | **Không thư viện**, giao diện tiếng Anh (Q4) | Mọi chuỗi server đều tiếng Anh | vue-i18n 11.4 (13 KB gz) |
| Kiểm tra mã | `vue-tsc` + test quét mã nguồn (§6.2); **không ESLint** ở bước này (Q13) | ESLint kéo thêm khoảng 100 package **[chưa kiểm số chính xác]** | eslint + eslint-plugin-vue |
| Test | **Vitest + Vue Test Utils + jsdom**; e2e **Playwright** với trình duyệt có sẵn (Q3) | §8 | happy-dom: ít package hơn (106 so với 125 **[đo]**) nhưng kém sát chuẩn |

So sánh biểu đồ (file phát hành đã minify, tự nén gzip trong bộ nhớ **[đo]**):

| Thư viện | License | min | gzip | Phụ thuộc | A11y |
|---|---|---|---|---|---|
| **uPlot 1.6.32** | MIT | 50 KB | **22 KB** | 0 | Canvas: không có sẵn, phải tự làm |
| Chart.js 4.6.1 | MIT | 205 KB | 69 KB | 1 | Canvas: như trên; quen thuộc hơn cho sinh viên |
| ECharts 6.1.0 | Apache-2.0 | gói 59 MB | — | 2 | Có `aria` tự sinh; quá nặng |
| SVG tự viết | — | ~3 KB | ~1 KB | 0 | Tốt nhất, nhưng tự viết trục thời gian và tooltip |

Dù chọn thư viện canvas nào, cách đáp ứng a11y là như nhau: `<figure>` có `role="img"` + `aria-label` tóm tắt ("AQI ở Hanoi 24 giờ qua: thấp nhất 95, cao nhất 104, mới nhất 95") + nút "Xem dạng bảng" hiện `<table>` thật (§3.6).

### 2.2 Danh sách package cần duyệt

Chưa cài. Chọn bản **mới nhất có tuổi từ 14 ngày trở lên** tại 2026-11-09, ghim chính xác (không `^`). Lý do: vue, vite, vitest, jsdom, Playwright đều vừa ra bản mới trong vòng 7 ngày; chờ 14 ngày giảm rủi ro chuỗi cung ứng. Số liệu từ npm registry **[đo]**.

**Runtime (vào bundle):**

| Package | Version | Ngày | License | Gói | gzip trong bundle |
|---|---|---|---|---|---|
| `vue` | 3.5.44 | 2026-10-13 | MIT | 2,5 MB | 42 KB (đo trên 3.5.45) |
| `vue-router` | 4.6.4 | 2025-12-11 | MIT | 0,6 MB | 10 KB |
| `leaflet` | 1.9.4 | 2023-05-18 | BSD-2-Clause | 3,6 MB | 41 KB + 3 KB CSS |
| `uplot` | 1.6.32 | 2025-03-14 | MIT | 0,5 MB | 22 KB + 1 KB CSS |

**Dev (không vào bundle):**

| Package | Version | Ngày | License | Node yêu cầu |
|---|---|---|---|---|
| `vite` | 8.3.5 | 2026-10-21 | MIT | `^20.19 \|\| >=22.12` |
| `@vitejs/plugin-vue` | 6.0.10 | 2026-10-10 | MIT | `^20.19 \|\| >=22.12` |
| `typescript` | 6.0.3 | 2026-04-16 | Apache-2.0 | `>=14.17` |
| `vue-tsc` | 3.3.13 | 2026-10-10 | MIT | — |
| `vitest` | 5.0.5 | 2026-10-15 | MIT | `^22.12 \|\| ^24 \|\| >=26` |
| `@vue/test-utils` | 2.5.1 | 2026-09-16 | MIT | — |
| `jsdom` | 30.1.3 | 2026-10-15 | MIT | `^22.22.2 \|\| ^24.15 \|\| >=26` |
| `@types/leaflet` | 1.9.22 | 2026-08-01 | MIT | — |
| `@playwright/test` | 1.64.1 | 2026-10-14 | Apache-2.0 | `>=20` |

**TypeScript 6.0.3, không phải 7.0.2 (`latest`):** bản 7 là bản viết lại, dùng binary riêng theo nền tảng; `vue-tsc` dựa trên API của TypeScript qua Volar, còn `typescript-eslint` mới nhất vẫn ghi `<6.1.0`. Tương thích của `vue-tsc` với TS 7 **[chưa kiểm]**.

**Toàn bộ cây phụ thuộc** (tự duyệt trên registry cho win32-x64, ước lượng; **`npm ci` thật có thể lệch nhẹ**) **[đo]**:

| | Số package | Giải nén | Advisory | Deprecated | Install script |
|---|---|---|---|---|---|
| Runtime | 27 | ~21 MB | **0** | 0 | 0 |
| Runtime + dev | 130 | **~130 MB** | **2 moderate** | 0 | 0 |

Không có xung đột peer dependency giữa các version trên **[đo]**. License trong cả cây: MIT 100, BSD-2 4, BSD-3 2, Apache-2.0 7, ISC 7, BlueOak-1.0.0 5, MPL-2.0 2 (`lightningcss`, chỉ công cụ build), MIT-0 2, CC0 1. Không có copyleft mạnh.

**Kết quả `npm audit` dự kiến:** `npm audit --omit=dev` sạch. `npm audit` đầy đủ báo **2 moderate**, cả hai chỉ ở dev và cùng đường phụ thuộc `@vue/test-utils` → `js-beautify@2.0.3`:

| Package | Bản | Advisory | Tình trạng |
|---|---|---|---|
| `glob` | 13.0.7 | GHSA-3g3m-2fjr-6pw4 (bỏ qua hủy `AbortSignal`) | `js-beautify` ghim `^13.0.6`; bản vá ở 14.x (`glob` latest 14.0.4) |
| `minimatch` | 10.2.6 | GHSA-g3hv-75wg-m249 (DoS qua mẫu glob) | Qua `glob` và `editorconfig`; vá ở `>=11.0.1` |

Hai lỗi cần kẻ tấn công điều khiển tham số của glob / mẫu glob; ở đây chúng chỉ chạy lúc test, không có đầu vào ngoài. Số trên lấy từ endpoint `advisories/bulk` với cây tự duyệt, chưa phải `npm audit` trên lockfile thật **[đo, gián tiếp]**. Xem Q2.

### 2.3 Cách cài (sau khi duyệt)

```
npm ci --ignore-scripts      # cả cây không có install script nào [đo]; chạy được hay không [chưa kiểm]
```

- Cache npm trỏ vào `.tmp/npm-cache` (`npm_config_cache`), không ghi `%LocalAppData%` (quy tắc 1).
- `package-lock.json` được commit.

### 2.4 Kích thước bundle dự kiến

Thư viện: 42 + 10 + 41 + 3 + 22 + 1 = **119 KB gzip** (trần, chưa tính tree-shaking). Mã ứng dụng **[chưa kiểm]**.
Tách chunk theo route: Leaflet chỉ tải ở `/`, uPlot chỉ tải ở `/regions/:slug`, admin riêng. Ngân sách: JS ban đầu ≤ 80 KB gzip, kiểm ở Bước 3a.

### 2.5 E2E không tải trình duyệt

`@playwright/test` với `channel: 'msedge'` (hoặc `'chrome'`) dùng trình duyệt đã có trên máy. Không chạy `playwright install` (khoảng vài trăm MB, ghi vào `%LocalAppData%`, trái quy tắc 1 và 3).
Đánh đổi: không kiểm được Firefox / Safari bằng tự động. Playwright 1.64 điều khiển Edge / Chrome 156 **[chưa kiểm]**.

---

## 3. Kiến trúc

### 3.1 Vị trí và cấu trúc

`frontend/` ở gốc repo (không nằm trong `src/`, vốn là .NET). `node_modules/`, `dist/`, `.tmp/` đã nằm trong `.gitignore` **[đo]**.

```
frontend/
  Dockerfile  nginx/default.conf  index.html  vite.config.ts  tsconfig*.json
  package.json  package-lock.json  playwright.config.ts  .env.example
  src/
    main.ts  App.vue
    router/index.ts            # meta: { requiresAuth, roles }; lazy import từng view
    api/
      client.ts                # NƠI DUY NHẤT gọi fetch()
      problem.ts               # ApiError, đọc ProblemDetails
      problemMessages.ts       # mã lỗi → câu cho người dùng
      types.ts                 # kiểu TS viết tay từ DTO / handoff
      environmental.ts  identity.ts  notifications.ts   # mỗi route một hàm có kiểu
    auth/                      # TS thuần, không import Vue
      session.ts               # đọc / ghi / kiểm ew.session, sự kiện storage
      locks.ts                 # LockProvider: Web Locks + hợp đồng thuê dự phòng
      refresh.ts               # RefreshCoordinator
      redirect.ts              # kiểm ?redirect= chống open redirect
      useSession.ts            # bọc reactive cho Vue
    notifications/             # poller.ts  leader.ts  useUnread.ts
    ratelimit/blocks.ts        # "bị chặn tới T" dùng chung giữa các tab
    composables/  components/  views/  styles/tokens.css
  tests/unit/  tests/component/  tests/fakes/  e2e/
```

Quy tắc phụ thuộc: `views → composables → api → auth`. `auth/` và `api/` không import Vue, để test trong môi trường node với đồng hồ giả.

### 3.2 Lớp gọi API duy nhất

`apiFetch(path, options)` là cửa duy nhất. Một test quét mã nguồn đỏ nếu `fetch(` xuất hiện ở file khác.

| Bước | Việc |
|---|---|
| Vào | Chỉ nhận đường dẫn bắt đầu bằng `/api/`, tự ghép `VITE_API_BASE_URL`. **URL tuyệt đối bị từ chối**, nên token không thể gửi nhầm ra origin khác |
| Rate limit | Nếu scope đang bị chặn (`ratelimit/blocks.ts`) thì trả lỗi ngay, không gọi mạng |
| Trước gửi | `auth: 'required' \| 'optional' \| 'none'`. Nếu có phiên và còn ≤ 60 s thì làm mới chủ động (§4.3). Không có phiên thì **không** gửi `Authorization` |
| Gửi | `credentials: 'omit'`, `AbortSignal` (hủy khi đổi route) + timeout 15 s (Gateway 10 s) |
| Sau nhận | `401` → §4.4; `429` → ghi khối chặn; lỗi khác → `ApiError` |

`X-Request-Id` **không gửi** từ client: GET ẩn danh sẽ mất tính "simple request" và phát sinh preflight. Chỉ đọc từ phản hồi.

Mỗi hàm endpoint khai báo sẵn policy rate limit của nó (theo §3.1 của handoff), nên `apiFetch` biết scope nào bị chặn.

### 3.3 Kiểu TypeScript

Không có OpenAPI trong backend (tìm `AddOpenApi`, `Swashbuckle`, `MapOpenApi` trong `src/` không thấy **[đo]**). Viết tay `api/types.ts` từ DTO và handoff §3.5. Chống lệch: fixture JSON sao từ các ví dụ **[đã kiểm]** của handoff, kiểm kiểu lúc build; Bước 3b chạy một kịch bản gọi cả 25 route thật và so tập khóa JSON với fixture.

### 3.4 Lỗi thống nhất

`ApiError { status, code, detail, traceId, requestId, retryAfter }`. Rẽ nhánh **chỉ theo `code`** (phần sau `/problems/`), không theo `detail`.

| Loại | Xử lý |
|---|---|
| Lỗi kiểm dữ liệu (400) | Hiện cạnh trường liên quan, câu lấy từ `problemMessages.ts` |
| `401` | Client xử lý (§4.4); view chỉ thấy khi phiên đã kết thúc |
| `403 forbidden` | Thử làm mới token đúng một lần rồi gọi lại (vai trò có thể vừa đổi, handoff §2.6); vẫn 403 → trang "không đủ quyền" |
| `404` thực thể | Trạng thái rỗng theo ngữ cảnh; `notification-not-found` → tải lại danh sách |
| `429` | Đếm ngược (§5.3) |
| `5xx`, mạng | Thông báo chung + nút thử lại |
| Mã lạ | Câu chung, luôn kèm `requestId` / `traceId` để báo lỗi (`ProblemMessage.vue`) |

Test bắt buộc: `problemMessages` phủ đủ danh mục ở Phụ lục A của handoff.

### 3.5 Ngôn ngữ

Tiếng Anh (Q4). Lý do: `title` / `body` / `advice` thông báo, `detail` lỗi, nhãn metric và nhãn mức đều do server trả bằng tiếng Anh. Giao diện tiếng Việt sẽ trộn hai thứ tiếng, trừ khi dịch toàn bộ phần server từ `rule.code` + `conditions`.
Ngày giờ bằng `Intl.DateTimeFormat` theo locale trình duyệt, có ghi múi giờ. `<html lang="en">`.

### 3.6 Khả năng tiếp cận (mục tiêu WCAG 2.2 AA)

| Chủ đề | Thiết kế |
|---|---|
| Điều hướng | Link "Skip to content"; đổi route thì chuyển focus tới `<h1>` và đặt `document.title` |
| Form | `<label>` thật, lỗi gắn `aria-describedby` + `aria-invalid`; `autocomplete` đúng (`email`, `current-password`, `new-password`) |
| Màu | **Không chỉ dùng màu**: luôn kèm nhãn chữ của mức |
| Huy hiệu | `aria-label="3 unread notifications"`; `aria-live="polite"` chỉ khi số tăng |
| Bản đồ | Danh sách xếp hạng là phương án tương đương đầy đủ (mỗi dòng là `<a>`). Marker có `title`, bàn phím theo mặc định Leaflet. Không `flyTo` khi `prefers-reduced-motion` |
| Biểu đồ | `figure` + `aria-label` tóm tắt + bảng dữ liệu (§2.1) |
| Lớp bản đồ | `<button aria-pressed>` thay cho `div` bấm được như prototype |

**Tương phản của màu server trên chữ trắng [đo, tính theo công thức WCAG]:**

| Màu | Mức | Chữ trắng | Chữ đen |
|---|---|---|---|
| `#2e7d32` | 0 | 5,13 ✓ | 4,10 |
| `#b78900` | 1 | **3,19 ✗** | 6,59 ✓ |
| `#e65100` | 2 | **3,79 ✗** | 5,54 ✓ |
| `#c62828` | 3 | 5,62 ✓ | 3,74 |
| `#6a1b9a` | 4 | 9,39 ✓ | 2,24 |
| `#4e342e` | 5 | 11,32 ✓ | 1,85 |
| `#9e9e9e` | No data | **2,68 ✗** | 7,84 ✓ |

Prototype dùng chữ trắng cho mọi mức, tức trượt AA ở 3 màu. Thiết kế: hàm chọn chữ đen hay trắng theo tương phản lớn hơn; màu nền vẫn do server cấp.

### 3.7 Responsive và làm mới dữ liệu

Một cột dưới 820px (như prototype), tối thiểu 320px; bảng rộng chuyển thành thẻ; vùng bấm tối thiểu 24×24px.

| Dữ liệu | Tần suất |
|---|---|
| R1, R2, R11 | Một lần mỗi phiên trang (cache trong bộ nhớ) |
| R3, R5, R6 | 60 s, chỉ khi tab hiện và đang ở màn hình đó |
| R4 | Khi đổi metric hoặc khoảng thời gian |
| R23 | §5 |

`stale: true` phải hiển thị rõ; khi cả 13 metric cùng stale thì có băng thông báo "Data may be out of date" kèm thời điểm `updatedAt`.
R4 không trả bucket rỗng: client tự chèn `null` khi khoảng cách giữa hai điểm vượt 1,5 lần `bucket` để biểu đồ ngắt đoạn thay vì nối thẳng.

---

## 4. Xác thực

### 4.1 Nơi lưu token: đánh đổi XSS và CSRF

| Phương án | XSS | CSRF | Đa tab / tải lại | Khả thi |
|---|---|---|---|---|
| Cookie `HttpOnly` | JS không đọc được | Có rủi ro, cần `SameSite` + token | Tốt | **Không**: backend trả token trong thân JSON, CORS không cho credentials (Identity §6.4) |
| Chỉ trong bộ nhớ | Mất khi đóng trang | Không | **Mất khi tải lại**; mỗi tab tự làm mới, dễ đụng độ | Được, UX kém |
| `sessionStorage` | Đọc được | Không | Không chia sẻ giữa tab | Được, cùng vấn đề |
| **`localStorage`** (đề xuất, Q9) | Đọc được | **Không** (Bearer không tự gắn vào request) | Chia sẻ, sống qua tải lại | Được |

Đề xuất: một khóa `ew.session` = `{v:1, accessToken, accessExpiresAtLocal, refreshToken, refreshExpiresAt, user}`.

Nói thẳng về rủi ro: một lỗi XSS đọc được **refresh token, tức quyền truy cập dài hạn** (trượt 7 ngày, tuyệt đối 30 ngày). Đề xuất vẫn giữ `localStorage` vì đa tab và tải lại cần nơi chia sẻ, và giảm rủi ro bằng: CSP không `unsafe-inline` (§6.1), không `innerHTML` với dữ liệu server, ít phụ thuộc runtime (27 package), xoay vòng có phát hiện dùng lại (kẻ cắp và chủ thật đụng nhau thì cả họ token bị thu hồi).

Access token để chung trong `ew.session`: XSS đọc được cái này thì cũng đọc được refresh token, tách ra không thêm an toàn.

Vai trò lấy từ `user.role` của phản hồi đăng nhập / làm mới; **không giải mã JWT** ở client. Vai trò ở client chỉ để ẩn hiện giao diện, server mới quyết định.

`localStorage` không dùng được (chế độ riêng tư, hết hạn mức): giữ phiên trong bộ nhớ của tab + băng cảnh báo.

### 4.2 Làm mới MỘT LẦN DUY NHẤT giữa các tab

Đã kiểm thật: hai refresh đồng thời với cùng token cho một 200 + một 401, và token của bên thắng cũng chết (handoff §2.3). Không có thời gian ân hạn.

```
refreshCoordinator.ensureFresh(failedAccessToken?):
  (gộp single-flight trong tab: đã có promise đang chạy thì trả promise đó)
  lock.request('ew-refresh', { timeout: 20 s }):
    s = session.read()
    nếu không có s            → ném SessionEnded
    nếu failedAccessToken và s.accessToken ≠ failedAccessToken
                              → return s          // tab khác đã làm mới xong
    nếu không có failedAccessToken và còn > 60 s → return s
    res = POST /auth/refresh (timeout 15 s, không qua interceptor)
    200                       → ghi session; return
    401 invalid-refresh-token → s2 = session.read()
                                nếu s2.refreshToken ≠ s.refreshToken → return s2   // dự phòng: tab khác thắng
                                xóa session; ném SessionEnded
    429                       → ghi khối chặn; ném RateLimited   (GIỮ phiên)
    mạng / 5xx / timeout      → ném Transient                    (GIỮ phiên)
```

Điểm thiết kế:

- **Chỉ `401 invalid-refresh-token` mới kết thúc phiên.** Mạng lỗi, `429`, `5xx` không đăng xuất người dùng.
- So sánh theo **access token đã bị 401** chứ không theo thời gian: tab nào có token mới rồi thì khỏi gọi.
- Hết thời gian chờ khóa (tab giữ khóa treo) → `Transient`, **không** đi vòng khóa.
- Mã `client.ts` không tự gọi `/auth/refresh`; chỉ `refresh.ts` được phép.

**Phương án dự phòng** khi `navigator.locks` không có (trình duyệt cũ; **hoặc truy cập qua HTTP bằng IP LAN**, vì Web Locks chỉ có trong secure context; `http://localhost` vẫn được tính là secure): hợp đồng thuê `ew.refresh.lease = {tabId, expiresAt}` trong `localStorage`, ghi rồi đọc lại sau 50 ms, chờ ngẫu nhiên 100–500 ms nếu thua. Phương án này **giảm chứ không loại bỏ** được đua; nếu hai tab vẫn đụng nhau thì người dùng phải đăng nhập lại. Hiện cảnh báo trong console dev khi dùng dự phòng.

`LockProvider` là interface, nên cùng bộ test chạy với cả hai cài đặt.

### 4.3 Token hết hạn giữa chừng

Hạn tính bằng **thời điểm nhận phản hồi + `expiresIn`** theo đồng hồ của máy, lưu `accessExpiresAtLocal`. Không dùng `accessTokenExpiresAt` để so (đồng hồ máy có thể lệch).
Làm mới chủ động **lúc sắp gửi request** khi còn ≤ 60 s; không dùng timer nền, vì timer bị bóp ở tab ẩn và mỗi tab sẽ có một timer. Nhánh 401 ở §4.4 là lưới an toàn cho đồng hồ sai, token bị thu hồi.

### 4.4 Xử lý 401 đúng một lần thử lại

```
gửi với token T
  401 và code = unauthorized và auth ≠ 'none':
      ensureFresh(T)
        SessionEnded → về /login?redirect=<đường hiện tại>, xong
        RateLimited / Transient → báo lỗi tạm thời cho view, GIỮ phiên, KHÔNG thử lại
      gửi lại đúng MỘT lần với token mới (cờ retried)
        vẫn 401 → xóa phiên, về /login, KHÔNG lặp
```

- Cờ `retried` nằm trên từng request; retry an toàn vì 401 nghĩa là request chưa được xử lý.
- `/auth/*` dùng `auth: 'none'`: `401 invalid-credentials` không bao giờ kích hoạt làm mới.
- Route công khai kèm token sai cũng đi nhánh này (handoff §1.5).

**Dùng lại refresh token:** server trả cùng một `401 invalid-refresh-token` cho token sai / hết hạn / bị thu hồi / dùng lại, nên client **không phân biệt được** và không cần: về `/login` với câu "Your session has ended. Please sign in again." Không nói "phát hiện đánh cắp".

**Mất phản hồi (rủi ro đã biết):** nếu server đã xoay token nhưng phản hồi không tới client, lần làm mới sau sẽ dùng token cũ → bị coi là dùng lại → phiên kết thúc. Không có cách né phía client khi backend không có ân hạn. Chấp nhận: người dùng đăng nhập lại.

### 4.5 Đăng xuất đa tab và đổi tài khoản

- Đăng xuất: trong khóa `ew-refresh` (để không đua với một lần làm mới đang chạy), đọc refresh token, **xóa `ew.session` trước**, rồi gọi R10; R10 lỗi vẫn coi là đã đăng xuất.
- Tab khác nhận sự kiện `storage` với giá trị `null` → dừng poller, xóa cache, về `/login` nếu đang ở trang cần đăng nhập.
- `storage` báo **`user.id` khác** (đăng nhập tài khoản khác ở tab kia) → xóa toàn bộ cache theo người dùng rồi tải lại trang, tránh hiển thị thông báo của người trước.
- Đổi mật khẩu thành công: xóa phiên, về `/login` (handoff §2.2).
- `?redirect=` chỉ nhận đường dẫn bắt đầu bằng đúng một `/` và không chứa `\` (chống open redirect); **từ chối cả `/login` và `/register`** (chống vòng lặp sau đăng nhập).

Sau đăng ký (`201`, không có token): chuyển sang `/login` với email điền sẵn, không tự đăng nhập (tiết kiệm một lần băm và một lượt `auth-strict`).

---

## 5. Thăm dò thông báo

### 5.1 Tab đại diện

| Việc | Thiết kế |
|---|---|
| Ai thăm dò | Tab **đang hiện**, giữ khóa `ew-poll-unread`. Tab ẩn không xin khóa |
| Khi bị ẩn | `AbortController` nhả khóa, tab hiện khác đang chờ sẽ nhận (nếu tab ẩn giữ khóa thì không ai thăm dò) |
| Phát số đếm | `BroadcastChannel('ew-unread')` cho mọi tab, kể cả tab ẩn |
| Không có Web Locks | Bầu chọn bằng `ew.poll.leader = {tabId, ts}`, ghi mỗi 20 s, `ts` cũ hơn 45 s thì tab khác nhận |
| Đăng xuất / chưa đăng nhập | Không chạy; nhả khóa |

### 5.2 Nhịp

- Chu kỳ **60 s** (`GET unread-count`, R23).
- Lưu `ew.unread.lastPollAt` trong `localStorage`. Tab mới làm đại diện chỉ chờ phần còn lại của 60 s; chuyển qua lại giữa các tab không tạo chùm yêu cầu.
- Khi tab hiện lại: thăm dò ngay nếu lần trước đã quá 60 s.
- Sau khi đánh dấu đã đọc: cập nhật số tại chỗ, phát qua kênh, lần thăm dò sau sẽ đối chiếu.
- Số **tăng** và hộp thư đang mở → hiện nút "N new notifications — Refresh" trong vùng `aria-live="polite"`; danh sách chỉ tải lại khi người dùng bấm (quyết định mới, §14.8).
- `capped: true` → hiện "1000+".

### 5.3 429 và lỗi

| Trường hợp | Xử lý |
|---|---|
| `429` | Đọc `Retry-After` (thiếu hoặc không phải số thì 60), ghi `ew.blockedUntil.account`; **mọi tab** dừng scope này tới hết hạn, cộng jitter 0–5 s |
| `401` | Qua `apiFetch` (§4.4); `SessionEnded` dừng poller |
| Mạng, `5xx` | Lùi 60 → 120 → 300 s, tối đa 300 s; không hiện thông báo lỗi mỗi lần; giữ số cũ và đánh dấu mờ |

`429` ở view: đếm ngược cạnh nút, khóa nút, **không** tự thử lại POST / PUT / DELETE. Phân biệt `too-many-attempts` và `too-many-requests` (handoff §2.5).

Tác dụng phụ cần biết: tab hiện đang thăm dò sẽ làm mới token mỗi 15 phút, nên phiên trượt mãi tới trần tuyệt đối 30 ngày. Không có đăng xuất do không hoạt động (Q11).

---

## 6. Bảo mật frontend

### 6.1 CSP (đặt ở nginx)

```
default-src 'none'; script-src 'self'; style-src 'self';
img-src 'self' data: https://tile.openstreetmap.org;
connect-src <API_ORIGIN>; font-src 'self'; manifest-src 'self';
base-uri 'none'; form-action 'none'; frame-ancestors 'none'
```

**`data:` trong `img-src` (quyết định sau B12, §16.4):** Leaflet 1.9.4 gán GIF `data:` vào `src` khi hủy hoặc gỡ tile. `data:` trong `img-src` không cho chạy script và không có đường ra mạng: việc gửi dữ liệu ra ngoài vẫn bị `connect-src` chặn, nên điều kiện Q9 (CSP vẫn chặn XSS đọc token) còn nguyên. Phương án lớp con `TileLayer` bị bỏ vì dựa vào hai hàm nội bộ của Leaflet và hành vi hủy request chưa đo. Không được thêm `https:`, `*` hay nguồn khác; chỉ thị khác giữ nguyên (`deployConfig.test.ts` đỏ nếu lệch).

| Điểm cần giữ để CSP chạy | Lý do |
|---|---|
| Không dùng `style="..."` tĩnh trong template và chuỗi HTML | Bị `style-src 'self'` chặn; Vue còn gom cây tĩnh lớn bằng `innerHTML` nên `style` tĩnh sẽ hỏng âm thầm. `:style` động dùng CSSOM nên không sao |
| `assetsInlineLimit: 0` | Bundle không tự phát sinh `data:` cho ảnh; `data:` trong `img-src` chỉ dành cho Leaflet |
| `form-action 'none'` | Form chỉ xử lý bằng JS; JS lỗi thì mật khẩu không bị gửi đi theo query |

Vite dev không đặt CSP, nên CSP **chỉ kiểm được ở container** (Bước 3a). Leaflet và uPlot chạy dưới CSP này: **đã kiểm** ở B12 (§16.11).
**Đã chốt:** nếu CSP làm hỏng Leaflet / uPlot ở B12 thì **DỪNG và báo; không tự nới `style-src` / `script-src`**.

Header khác: `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: strict-origin-when-cross-origin` (xem §6.5).

### 6.2 Không chèn HTML từ dữ liệu server

- Cấm `v-html`, `innerHTML`, `outerHTML`, `insertAdjacentHTML`, `document.write`, `eval`. **Test quét mã nguồn** đỏ nếu xuất hiện.
- `body` thông báo: `{{ }}` + `white-space: pre-wrap`.
- **Leaflet nhận chuỗi là chèn HTML** (`divIcon({html})`, `bindPopup`, `bindTooltip`). Thiết kế: luôn truyền `HTMLElement` tạo bằng `createElement` + `textContent`; test đưa tên vùng chứa `<img onerror>` phải ra văn bản. Tính năng truyền `HTMLElement` cho `divIcon` **[chưa kiểm trên 1.9.4]**.

### 6.3 Bí mật và biến môi trường

- Bundle **không chứa bí mật nào**: backend không có khóa dành cho client; Vue không dùng API key.
- Biến `VITE_*` đi thẳng vào bundle nên **chỉ chứa giá trị công khai**. Biến duy nhất: `VITE_API_BASE_URL`.
- `frontend/` có `.env.example` riêng; `envDir` là `frontend/`, **không bao giờ** trỏ về gốc repo (nơi có `.env` bí mật).
- API key mới tạo: chỉ giữ trong biến của component, hiện một lần, không vào storage, xóa khi rời trang.
- `build.sourcemap: false`. Không log token, mật khẩu, email.
- Bước 3a quét `dist/` tìm `JWT_`, `INTERNAL_API`, `WAQI`, `eyJ`, `ewr_`, `ewk_`.

### 6.4 CORS và cách gọi API: gọi thẳng Gateway, không proxy

| Phương án | Ưu | Nhược |
|---|---|---|
| **Gọi thẳng `http://localhost:5000`** (đề xuất) | Dev giống production; kiểm được CORS thật, đúng yêu cầu handoff §1.2 | Có preflight |
| Vite proxy lúc dev (Identity §13 từng gợi ý) | Không cần CORS lúc dev | Che lỗi CORS; dev khác production |
| nginx proxy `/api` khi deploy | Cùng origin, không preflight | Thêm một tầng; lệch khỏi thiết kế Gateway là cửa duy nhất |

Gateway chỉ cho **đúng một origin**, so khớp tuyệt đối: `http://localhost:5173`. `http://127.0.0.1:5173` sẽ bị chặn. Vì vậy Vite đặt `strictPort: true` (không tự nhảy sang 5174) và container chạy ở cùng cổng host (§7.2).

### 6.5 Tile OpenStreetMap

Chính sách OSM **[đo: đọc trang `operations.osmfoundation.org/policies/tiles/`]** yêu cầu: ghi công hiển thị rõ, trình duyệt gửi `Referer` hợp lệ, **không đặt `Referrer-Policy` chặn Referer**, không tải trước hàng loạt, không gửi `no-cache`.

Hệ quả: **nginx không được chép `Referrer-Policy: no-referrer` của Gateway**, nếu không tile có thể bị từ chối. Dùng URL `https://tile.openstreetmap.org/{z}/{x}/{y}.png` thay cho `{s}.` của prototype. OSM có chấp nhận Referer từ `localhost` không **[chưa kiểm]**. Không có Internet (phòng lab): nền bản đồ trống nhưng marker và danh sách xếp hạng vẫn dùng được.

---

## 7. Triển khai

### 7.1 Dockerfile hai tầng

| Tầng | Image | Việc |
|---|---|---|
| build | `node:24.16.0-alpine3.24` (cùng Node với máy dev; bản `24-alpine` 60 MB nén **[đo]**) | `npm ci --ignore-scripts`; `vue-tsc`; `vite build` với `ARG VITE_API_BASE_URL` |
| runtime | `nginxinc/nginx-unprivileged:1.30.6-alpine3.24` (bản `stable-alpine` 24 MB nén **[đo]**) | Chép `dist/` + `default.conf` |

**Đã chốt:** image ghim tag version cụ thể, không dùng tag trôi (`24-alpine`, `stable-alpine`); hai tag trên đã tra có trên Docker Hub **[đo]**.

Vì sao image `unprivileged`: chạy không root, nghe 8080, khớp quy ước "container 8080" của repo. Thay thế: `nginx:stable-alpine` (25 MB), master chạy root.
`API_ORIGIN` của CSP và `VITE_API_BASE_URL` lấy từ **cùng một build arg**, để hai giá trị không lệch nhau.

Context là repo root theo quy ước, Dockerfile ở `frontend/`. **Phải `COPY` từng đường dẫn, không `COPY . .`**, vì `.dockerignore` gốc **không loại `.env`** **[đo]** (hiện an toàn chỉ vì các Dockerfile khác đều COPY cụ thể). Đề xuất thêm `.env` vào `.dockerignore` trong một commit nhỏ riêng.

nginx: SPA fallback `try_files $uri /index.html`; `index.html` `no-cache`; asset có hash `immutable`; `/health` trả 200.

### 7.2 Compose

| Mục | Giá trị |
|---|---|
| Service | `frontend`, chỉ build image này, không `--build` toàn bộ |
| Cổng | `${FRONTEND_PORT:-5173}:8080` |
| Build arg | `VITE_API_BASE_URL: ${FRONTEND_API_ORIGIN:-http://localhost:5000}` |
| Thêm vào `.env.example` | `FRONTEND_PORT`, `FRONTEND_API_ORIGIN` (chỉ tên + giá trị công khai) |
| CORS | Giữ mặc định `GATEWAY_CORS_ORIGIN=http://localhost:5173`. Đổi `FRONTEND_PORT` thì phải đổi biến này |

Cổng 5173 trùng với Vite dev có chủ đích: một giá trị CORS phục vụ cả hai. Không chạy hai thứ cùng lúc. Không đổi mã Gateway (quy tắc 7).

### 7.3 Chạy dev không Docker

```bash
docker compose up -d --no-build postgres rabbitmq mailhog identity-api environmental-api notification-worker gateway
# dừng service frontend nếu đang chạy (cùng cổng 5173)
cd frontend && npm run dev     # http://localhost:5173, strictPort
```

### 7.4 Ảnh hưởng ổ C (quy tắc 11)

Dư địa thật: **6,3 − 5,0 = 1,3 GB**. Ước lượng, chưa đo:

| Khoản | Ước lượng |
|---|---|
| `frontend/node_modules` (host) | ~130 MB **[đo trên registry]** |
| Cache npm trong `.tmp/` | ~60 MB, xóa được |
| Image `node:24.16.0-alpine3.24` giải nén | ~170 MB |
| Layer `npm ci` trong build | ~130 MB |
| Image runtime + dist | ~65 MB |
| **Tổng** | **~550 MB** |

Còn lại khoảng 5,7 GB sau Bước 3a. Dư địa mỏng: các lần chạy trước đã tự mất khoảng 0,2 GB (log và dữ liệu Docker). Đo trước và sau mỗi lần build; dưới 5 GB thì dừng. Tôi không prune (quy tắc 11); xem Q10.

---

## 8. Kiểm thử

### 8.1 Đơn vị và thành phần (Vitest)

Bộ giả dùng chung (`tests/fakes/`): `FakeLockManager` (FIFO), `FakeStorage` (phát sự kiện `storage` sang "tab" khác), `FakeBroadcastChannel`, `FakeIdentity` (mô phỏng đúng xoay vòng và thu hồi cả họ khi dùng lại), đồng hồ giả. "Hai tab" là hai `RefreshCoordinator` dùng chung bộ giả.

| Nhóm | Ca bắt buộc |
|---|---|
| `session` | Đọc / ghi; JSON hỏng → xóa; sai `v` → xóa; `localStorage` ném lỗi → bộ nhớ; sự kiện `storage` |
| `refresh` | Hai tab → **đúng 1** POST refresh; năm request song song một tab → 1; tab thua dùng token mới; `401` kết thúc phiên; **`429`, `5xx`, mạng giữ phiên**; timeout khóa; response thiếu trường; cả hai `LockProvider` |
| `client` | Gắn Bearer; không có phiên thì **không** có header; URL tuyệt đối bị từ chối; làm mới chủ động ở 61 s / 59 s; 401 → làm mới → thử lại **đúng 1 lần**; 401 lần hai → về login, không lặp; `/auth/*` không kích hoạt làm mới; 403 làm mới một lần; khối chặn 429 |
| `problem` | Đủ trường; thân không phải JSON; `Retry-After` thiếu / rác; `problemMessages` phủ đủ Phụ lục A |
| `redirect` | `/x` nhận; `//evil`, `/\evil`, `https://evil`, rỗng, `/login`, `/register` bị bỏ |
| `poller` | 60 s; dừng khi ẩn; chạy ngay khi hiện lại nếu đã quá 60 s; một đại diện giữa nhiều tab; đổi đại diện không tạo chùm; `Retry-After`; lùi khi mạng lỗi; dừng khi đăng xuất |
| Router | Chưa đăng nhập → `/login`; sai vai trò → trang không đủ quyền |
| Thành phần | `MetricCard` (`unit: ""`, `value: null`, stale); chọn màu chữ; form subscription (`ineffective-subscription`); inbox (cursor, `null`, `read-all` với `upTo` là id mới nhất); badge `1000+`; đếm ngược 429 |
| Bản đồ / biểu đồ | Tên vùng chứa HTML ra văn bản; chèn `null` khi có khoảng trống; không có AQI → "No data" |
| Quét mã nguồn | Cấm `v-html` và nhóm API §6.2; `fetch(` chỉ ở `client.ts`; `/auth/refresh` chỉ ở `refresh.ts`; `style="` trong `.vue` |

Mọi test không gọi mạng thật, không chạm service đang chạy (quy tắc 4).

### 8.2 Thử đột biến phần xác thực (quy tắc 13)

Làm tay: sửa tạm từng chỗ, chạy test, phải đỏ, khôi phục. Không thêm Stryker (thêm package).

| ID | Đột biến | Test phải đỏ |
|---|---|---|
| M01 | Bỏ khóa quanh refresh | Hai tab → 1 POST |
| M02 | Bỏ đọc lại session sau khi có khóa | Tab thua không gọi lại |
| M03 | Luôn gọi refresh dù access token đã đổi | như trên |
| M04 | Bỏ single-flight trong tab | 5 request → 1 POST |
| M05 | Thử lại 2 lần sau 401 | Đúng một lần thử lại |
| M06 | Bỏ cờ `retried` | Không lặp vô hạn |
| M07 | Interceptor chạy trên `/auth/*` | Sai mật khẩu không gọi refresh |
| M08 | Coi mọi 401 là cần làm mới | `invalid-credentials` |
| M09 | Xóa phiên khi refresh 429 | Giữ phiên |
| M10 | Xóa phiên khi refresh lỗi mạng / 5xx | Giữ phiên |
| M11 | Không xóa phiên khi `invalid-refresh-token` | Về login |
| M12 | Bỏ đọc lại sau 401 | Dự phòng, tab khác thắng |
| M13 | Không lưu refresh token mới | Lần làm mới sau hợp lệ |
| M14 | Tính hạn bằng `accessTokenExpiresAt` | Đồng hồ máy lệch |
| M15 | Ngưỡng chủ động thành 0 / vô cực | 61 s / 59 s |
| M16 | Bỏ listener `storage` | Đăng xuất đa tab |
| M17 | Không xóa phiên khi R10 lỗi | Đăng xuất offline |
| M18 | Đăng xuất ngoài khóa | Không đua refresh |
| M19 | Đổi `user.id` không xóa cache | Đổi tài khoản |
| M20 | Gửi `Bearer undefined` khi không có phiên | Không có header |
| M21 | Cho phép URL tuyệt đối | Từ chối |
| M22 | `redirect` chấp nhận `//evil` | Chống open redirect |
| M23 | JSON hỏng không bị xóa | `session` |
| M24 | Lease dự phòng không đọc lại | Fallback |
| M25 | 403 làm mới nhiều lần | Một lần |
| M26 | Poller bỏ qua `Retry-After` | Tôn trọng 429 |
| M27 | Poller chạy khi ẩn | Dừng khi ẩn |
| M28 | Không nhả khóa khi ẩn | Đại diện chuyển tab |
| M29 | Guard router bỏ kiểm vai trò | Router |
| M30 | Gỡ quy tắc cấm `v-html` trong test quét | Test quét có ca đối chứng |

Đột biến nào sống thì báo, kèm lý do; không sửa test cho xanh giả.

### 8.3 Trình duyệt thật (Bước 3b, Playwright + Edge hoặc Chrome, gọi Gateway thật)

| ID | Kiểm | Tiêu chí đạt |
|---|---|---|
| B1 | CORS preflight `POST` + `Authorization` + JSON (`read-all`, `/me/password`) | Preflight 204, request thật chạy, JS đọc được |
| B2 | Preflight `GET` + `Authorization`; `PUT`, `PATCH`, `DELETE` | Như trên |
| B3 | JS đọc `Retry-After`, `X-Request-Id` ở 401 / 429 | Có giá trị |
| B4 | **Refresh đa tab**: 2–3 tab, token sắp hết hạn, kích hoạt cùng lúc | Đúng 1 POST refresh (đếm ở tầng route), không tab nào bị đăng xuất |
| B5 | Đóng tab đang giữ khóa | Tab còn lại vẫn làm mới được |
| B6 | Web Locks tắt giả lập | Dự phòng chạy trong luồng thường |
| B7 | Token hết hạn thật (Identity tạm `Jwt__AccessTokenLifetime=00:01:00`, cách trong CLAUDE.md) | Refresh, thử lại một lần |
| B8 | Dùng lại refresh token cũ | Về `/login`, không treo |
| B9 | Đăng xuất đa tab; đổi tài khoản giữa các tab | Mọi tab cập nhật; không lộ dữ liệu người trước |
| B10 | `429 too-many-requests` và `too-many-attempts` | Đếm ngược đúng, không gọi lại sớm |
| B11 | Thăm dò: đếm yêu cầu trong vài phút với 3 tab | Một tab gọi; ẩn tab thì dừng |
| B12 | CSP | 0 vi phạm (`securitypolicyviolation`) trên mọi màn hình |
| B13 | Tile OSM | Có ảnh, Referer được gửi |
| B14 | a11y thủ công: chỉ bàn phím qua các màn hình chính | Không kẹt focus |
| B15 | **N4** | Bên dưới |

**N4 (~51 ms khi client ghi header và body thành hai lần TCP): xác nhận hoặc bác bỏ.** Đo bằng `performance.now()` quanh `fetch` trong trang, sau khi preflight đã vào cache; `POST /api/notifications/read-all` có thân so với `GET /api/notifications/unread-count`, xen kẽ, **n = 150 mỗi nhóm**, Edge và Chrome. Đặt tiêu chí trước: chênh trung vị **≥ 30 ms** là xác nhận, **< 10 ms** là bác bỏ, ở giữa thì báo "không kết luận". Không dùng Resource Timing chi tiết vì Gateway không gửi `Timing-Allow-Origin`. Nguyên nhân (giả thuyết Nagle + delayed ACK) không phải mục tiêu; chỉ báo số đo.

Không kiểm được tự động: Firefox, Safari (parse ngày, Web Locks).

---

## 9. Thứ tự commit và các bước kiểm

| Bước | Commit | DỪNG |
|---|---|---|
| **2a** | (1) `chore(frontend)`: khung Vite + lockfile (sau khi package được duyệt, đo ổ C); (2) `api/types` + `problem` + fixture; (3) `auth/` + bộ giả + test; (4) `client.ts` + test; thử đột biến M01–M30 | **DỪNG**: số test, kết quả đột biến |
| **2b** | (5) router, layout, S3; (6) S1 + bản đồ; (7) S2 + biểu đồ; (8) S4; (9) S5 + poller; (10) S6, S7; (11) S8; (12) Dockerfile, nginx, compose, `.env.example` (commit riêng) | **DỪNG**: số test, kích thước bundle |
| **3a** | Build **chỉ** image frontend; đo ổ C trước / sau; header, CSP, SPA fallback, không root, restart; quét bí mật `dist/` | **DỪNG** |
| **3b** | B1–B15, kiểm 25 route và tập khóa JSON; dữ liệu `@test.invalid`, hạn mức nâng tạm bằng biến shell | **DỪNG** |
| **3c** | Kịch bản đầy đủ: đăng ký → đăng nhập → đăng ký vùng → `publish-event` → huy hiệu → hộp thư → đánh dấu đã đọc; bốn database và hàng đợi về baseline, in số dòng trước khi xóa, không TRUNCATE | **DỪNG** |
| Sau cùng | Cập nhật `CLAUDE.md` (commit riêng) | |

Tuân thủ 13 quy tắc: file tạm chỉ ở `.tmp/` (cả cache npm); cài package phải chờ duyệt danh sách §2.2; không `playwright install`; không chạm `.env`, không `docker compose config`; không push; không sửa Contracts hay service; Docker không `prune`, không `down -v`; thử đột biến §8.2.

---

## 10. Câu hỏi mở

### Đã chốt (chủ dự án duyệt 2026-11-09)

Cả 15 câu theo đề xuất mặc định trong bảng dưới, riêng:

| Câu | Quyết định |
|---|---|
| Q2 | Duyệt **đúng 13 package ở §2.2, ghim chính xác** (không `^`). **Không thêm** ESLint, Pinia, axios hay package nào ngoài danh sách |
| Q9 | Chấp nhận `localStorage`, **kèm điều kiện B12 (CSP, 0 vi phạm) phải đạt** |
| Q10 | Chủ dự án tự dọn ổ C trước Bước 3a |

Thêm ba chỉnh sửa: (a) CSP làm hỏng Leaflet / uPlot ở B12 thì DỪNG và báo, không tự nới (§6.1); (b) image Docker ghim tag version (§7.1); (c) `?redirect=` từ chối cả `/login` và `/register` (§4.5).

### Danh sách câu hỏi và đề xuất mặc định

Đánh dấu ★ là 5 câu quan trọng nhất.

| # | Câu hỏi | Đề xuất mặc định |
|---|---|---|
| ★ **Q1** | Đề bài / proposal không có trong repo. Phạm vi §1.1 có đủ không? Có cần màn hình mà **backend chưa có API** (cảnh báo đang hoạt động theo vùng, nhật ký raised / resolved, bảng nguồn dữ liệu) không? | Làm đúng §1.1, bỏ các mục đó và nêu trong báo cáo. Cho tôi file đề bài nếu có; nếu rubric bắt buộc thì phải mở việc backend riêng |
| ★ **Q2** | Duyệt danh sách §2.2 (13 package trực tiếp, ~130 MB)? Chấp nhận 2 advisory moderate chỉ ở dev (`glob`, `minimatch` qua `@vue/test-utils`)? | Duyệt; chấp nhận vì không nằm trong bundle. Không `overrides` sang `glob` 14 (khác major với `^13.0.6` của `js-beautify`) |
| ★ **Q3** | E2E: có dùng Playwright với Edge / Chrome sẵn trên máy không? | **Có**. Nhiều mục chỉ kiểm được bằng trình duyệt (B1–B15). Không tải trình duyệt riêng |
| Q4 | Ngôn ngữ giao diện? | **Tiếng Anh** (server trả tiếng Anh; giảng viên UK) |
| Q5 | Pinia hay composable? | **Composable**; đổi sau rất cục bộ |
| Q6 | Thư viện bản đồ? | **Leaflet + OSM** |
| Q7 | Có làm trang admin không? | **Có, tối thiểu, làm cuối** (4 route đã sẵn) |
| Q8 | Biểu đồ: uPlot hay Chart.js? | **uPlot** (22 KB so với 69 KB). Chọn Chart.js nếu nhóm muốn thư viện quen thuộc hơn |
| ★ **Q9** | Lưu `ew.session` (có refresh token) trong `localStorage`, chấp nhận rủi ro XSS đã nêu ở §4.1? | **Có**. Thay thế: chỉ trong bộ nhớ, đăng nhập lại mỗi lần tải trang |
| ★ **Q10** | Ổ C chỉ dư 1,3 GB trên sàn 5 GB. Bạn có muốn tự dọn trước Bước 3a không? | Giữ nguyên, đo từng bước; nếu dưới 5 GB tôi dừng và báo. Nên dọn được ≥ 1 GB thì an toàn hơn |
| Q11 | Có đăng xuất do không hoạt động không? Tab mở sẽ giữ phiên tới 30 ngày | Không (backend chỉ có trần tuyệt đối) |
| Q12 | Chia việc giữa 3 thành viên? | **A** (nhạy cảm): `auth/`, `client.ts`, S3, S6–S8. **B**: S1, S2, bản đồ, biểu đồ. **C**: S4, S5, poller. Theo docx 02 (05/11) hai thành viên còn lại chưa bắt đầu và chưa được mời vào repo, nên cần push trước (bạn tự làm) |
| Q13 | Có thêm ESLint không? | Chưa; dùng `vue-tsc` + test quét mã. Thêm ở Phase 3 nếu nhóm muốn |
| Q14 | Chính sách version: bản từ 14 ngày tuổi trở lên, ghim chính xác? | **Có** |
| Q15 | CI: thêm job frontend vào `.github/workflows/ci.yml`? | Để Phase 3 cùng việc sửa CI đang thiếu `postgres` / `rabbitmq` |

---

## 11. Giới hạn đã biết và điều chưa kiểm chứng

**Chỉ dựa vào tài liệu hoặc suy luận, chưa chạy gì:** toàn bộ thiết kế này. Không có dòng mã nào được viết hoặc chạy.

| Mục | Tình trạng |
|---|---|
| Web Locks, `BroadcastChannel`, CORS trong trình duyệt thật | **[chưa kiểm]** Backend mới kiểm bằng `curl`; hành vi trình duyệt chỉ là kỳ vọng |
| `npm ci --ignore-scripts`, cây phụ thuộc thật | **[chưa kiểm]** Số liệu lấy từ registry bằng công cụ tự viết; `npm audit` trên lockfile thật có thể khác |
| Kích thước mã ứng dụng, ngân sách 80 KB | **[chưa kiểm]** Mới có số của thư viện |
| Dung lượng Docker §7.4 | **[chưa kiểm]** Ước lượng từ kích thước nén |
| Leaflet / uPlot dưới CSP chặt; `divIcon` nhận `HTMLElement` | **[chưa kiểm]** |
| OSM chấp nhận Referer `localhost`; Internet ở phòng lab | **[chưa kiểm]** |
| Playwright 1.64 với Edge / Chrome 156 | **[chưa kiểm]** |
| `vue-tsc` 3.3 với TypeScript 6.0.3 | **[chưa kiểm]** Peer `>=5.0.0` cho phép |
| Firefox, Safari | Không có trên máy; chỉ kiểm được thủ công nếu nhóm có |
| N4 | Chưa rõ tồn tại trên trình duyệt (§8.3) |
| Chế độ `Live` của Ingestion qua giao diện | Chưa kiểm (handoff §8); mặc định `Simulated` |
| Nội dung proposal | Chỉ biết gián tiếp (§0.2) |

**Hạn chế sẵn có của backend mà UI không né được** (chi tiết ở handoff §8):

- Token đã thu hồi còn đọc được thông báo của chính chủ tối đa ~15′30″.
- Không có push; độ trễ hiển thị thông báo tới 60 s, cộng chu kỳ Ingestion 15 phút.
- Mất phản hồi của `/auth/refresh` có thể buộc đăng nhập lại (§4.4).
- `activeAlerts` luôn `null`; hướng gió và điểm cháy là mô phỏng.
- HTTP thuần ở dev; truy cập qua IP LAN làm mất Web Locks (§4.2).
- XSS đọc được token (§4.1): đây là rủi ro được chấp nhận có ý thức, không phải đã loại bỏ.

---

## 12. Kết quả Bước 2a (2026-11-09)

Chỉ phần lõi: khung dự án, kiểu API, xác thực, client. Chưa có màn hình, router, Docker. **Chưa chạy trên trình duyệt thật.**

### 12.1 Commit

| Commit | Nội dung |
|---|---|
| `2a47565` | Ghi quyết định đã chốt vào §10 và 3 chỉnh sửa |
| `069bc05` | Khung Vite + TS strict + lockfile |
| `7c6d6d9` | `.dockerignore` loại `.env`, `**/.env` |
| `0231576` | `api/types.ts`, `problem.ts`, `problemMessages.ts`, fixture |
| `42f5787` | `auth/` + bộ giả |
| `baf9866` | `api/client.ts`, `ratelimit/blocks.ts`, test quét mã nguồn |
| `a724df7` | Sửa lỗi và thêm test do thử đột biến phát hiện |

### 12.2 Test

**278 test, 9 file, tất cả xanh**; `vue-tsc` và `vite build` xanh.

| File | Số test | | File | Số test |
|---|---|---|---|---|
| `client.test.ts` | 57 | | `session.test.ts` | 37 |
| `problem.test.ts` | 43 | | `sourceScan.test.ts` | 24 |
| `refresh.test.ts` | 41 | | `locks.test.ts` | 20 |
| `redirect.test.ts` | 37 | | `blocks.test.ts` | 15 |
| | | | `project.test.ts` | 4 |

`problem.test.ts` đối chiếu `problemMessages` với **Phụ lục A của handoff và với mã lỗi trong 4 file C#** (13 + 29 + 4 + 7 mã).

Các nhóm test ở §8.1 **chưa làm vì mã thuộc 2b**: `poller`, Router, Thành phần, Bản đồ / biểu đồ.

### 12.3 npm audit thật so với dự đoán (§2.2)

| Hạng mục | Dự đoán | Thật |
|---|---|---|
| `npm audit --omit=dev` | 0 | **0** |
| `npm audit` đầy đủ | 2 moderate | **5 moderate, 0 high, 0 critical** |
| 13 package trực tiếp | đúng bản §2.2 | **khớp cả 13** |
| Package runtime | 27 | 28 |
| Package cài trên máy (`npm ls --all`) | ~130 | **128** |
| Mục trong lockfile | — | 153 (gồm binary của nền tảng khác, không cài) |
| Install script | 0 | 0 trên máy này (`fsevents` có script nhưng chỉ cho macOS, không cài) |
| `node_modules` | ~130 MB | 139 MB |
| Cache npm | ~60 MB | **222 MB** (đã xóa) |

**Lệch 2 → 5 chỉ là cách đếm:** vẫn đúng 2 advisory đã dự đoán (GHSA-3g3m-2fjr-6pw4 `glob`, GHSA-g3hv-75wg-m249 `minimatch`); npm đếm thêm các package nằm trên đường phụ thuộc (`@vue/test-utils`, `js-beautify`, `editorconfig`). Không chạm điều kiện DỪNG: runtime sạch, không có High, không lệch version. Bản sửa npm đề xuất là hạ `@vue/test-utils` xuống 2.4.11, nằm ngoài danh sách đã duyệt nên không làm.

Ổ C: 6,3 GB trước khi cài → 5,9 GB sau khi cài → **6,1 GB** sau khi xóa cache.

### 12.4 Thử đột biến (§8.2)

Làm tay bằng script: sửa tạm, chạy toàn bộ test, khôi phục. SHA-256 của 25 file trong `src/` và `tests/` trước và sau: **không đổi**.

| | Số đột biến | Đỏ | Sống |
|---|---|---|---|
| Danh sách §8.2 đã chạy (M01–M25, M30, gồm các biến thể a, b, c...) | 39 | 38 | 1 |
| Bổ sung cho phần đã viết (C01–C30) | 30 | 30 | 0 |
| **Tổng** | **69** | **68** | **1** |

**Sống: M22b** (bỏ `url.origin !== BASE` trong `safeRedirect`). **Tương đương, có chứng minh:** tới dòng đó, chuỗi đã bắt đầu bằng đúng một `/`, không có `\` hay ký tự điều khiển; theo chuẩn URL, đường dẫn như vậy luôn giữ origin của base, nên điều kiện không thể đúng. Là lớp phòng thủ dư; bỏ cả lớp này lẫn kiểm `//` (M22) thì test đỏ.

**M26–M29 chưa chạy được:** ba cái là của poller, một cái của router, mã đều thuộc 2b và **phải chạy ở 2b**. Phần tương ứng đã có ở client: C01 (bỏ qua `Retry-After`) đỏ.

Lần chạy đầu có 5 đột biến sống; xử lý:

| Đột biến | Kết luận | Xử lý |
|---|---|---|
| **C25** | **Lỗi thật** | Trần 1 giờ chỉ áp lúc đọc, nên `ew.blockedUntil` bị sửa thành quá xa thì bị chặn mãi mãi. Giá trị quá xa nay bị bỏ qua |
| M04 | Thiếu test | Khi refresh thành công, khóa + đọc lại đã đủ; khác biệt chỉ lộ khi **thất bại**: 5 lời gọi tạo 5 POST. Đã thêm ca này |
| M15b | Thiếu test | Thêm test: token còn hạn thì không lấy khóa |
| M22a | Thiếu test | Thêm ca `//envirowatch.invalid/x` |
| M22b | Tương đương | Như trên |

### 12.5 Lỗi thật test đã bắt được

1. **Open redirect:** `/.//evil.example` và `/a/..//evil.example` qua được bản đầu của `safeRedirect`, vì sau chuẩn hóa `pathname` thành `//evil.example`. Đã sửa, kiểm **sau** chuẩn hóa.
2. **Chặn vĩnh viễn** do giá trị `ew.blockedUntil` bị sửa (C25 ở trên).

### 12.6 Khác với thiết kế

| Mục | Khác gì | Lý do |
|---|---|---|
| `auth/clock.ts` | Thêm file | Để test nhiều tab bằng đồng hồ giả |
| `auth/useSession.ts` | Dời sang 2b | Bọc Vue, chưa có màn hình dùng |
| §4.3 | Làm mới chủ động thất bại mà token còn hạn thì **vẫn gửi** bằng token hiện tại; đã hết hạn thì báo lỗi, không gửi | Thiết kế chưa nói rõ |
| §5.3 | `too-many-attempts` **không** chặn cả scope | Đó là khóa theo email; email khác vẫn đăng nhập được |
| §4.4 | Trên route công khai, `SessionEnded` cũng ném ra (không tự gửi lại ẩn danh) | Phiên đã xóa nên view gọi lại sẽ là ẩn danh; 2b quyết định có về `/login` không |
| §8.1 | Quy tắc `/auth/refresh` bỏ qua đường import `../auth/refresh` | Lúc đầu báo nhầm chính dòng import |

Các điểm **[chưa kiểm]** ở §11 nay đã rõ: `vue-tsc` 3.3 chạy được với TypeScript 6.0.3; cài bằng `--ignore-scripts` chạy được.

### 12.7 Chưa kiểm chứng

- **Toàn bộ hành vi trình duyệt thật** (Web Locks, `BroadcastChannel`, CORS): các test dùng bộ giả.
- **`FakeIdentity` mô phỏng theo handoff §2.3, chưa đối chiếu lại với service thật**; làm ở Bước 3b.
- `FakeBroadcastChannel` mới có test của chính nó; poller dùng ở 2b.
- `npm ci` chưa chạy lần nào (mới `npm install`); chạy ở Bước 3a.
- Phương án dự phòng lease chỉ kiểm được bằng cách ép xen kẽ trong test; trên trình duyệt thật vẫn có thể đụng độ (§4.2).

**Sự cố quy trình:** 6 lệnh `npm run` đầu chạy thiếu `npm_config_cache`, nên npm ghi 6 file log (không có bí mật) vào `%LocalAppData%\npm-cache\_logs`, trái quy tắc 1. Đã xóa đúng 6 file đó, các lệnh sau đều đặt biến này.

---

## 13. Kết quả Bước 2b-1 (2026-11-09)

S1, S2, S3, router, layout, lớp dữ liệu dùng chung. Chưa có S4–S8, poller thông báo, Docker. **Vẫn chưa chạy trên trình duyệt thật.**

### 13.1 Đầu bước

| Kiểm tra | Kết quả |
|---|---|
| `npm ci --ignore-scripts` | Chạy được, **128 package**, SHA-256 `package-lock.json` không đổi. Ổ C 6,1 GB trước và sau |
| Advisory thật (`npm audit --json`) | Đúng 2 ID: **GHSA-3g3m-2fjr-6pw4** (`glob`, 13.0.7) và **GHSA-g3hv-75wg-m249** (`minimatch`, 10.2.6); 5 mục moderate là 2 advisory này + 3 package trên đường phụ thuộc `@vue/test-utils` → `js-beautify` → (`glob`, `editorconfig`); cả 5 `dev=true`. `--omit=dev`: 0 |
| Test `safeRedirect` | Thiếu `/%2f/evil`; đã thêm cùng `/\evil`, `/\t/evil`, `///evil`, `/.//evil`, ký tự điều khiển, `/%2e%2e//evil`, `/%2e%2e/login`. Mã nay chặn `%2f` và `%5c` trong đường dẫn |

### 13.2 Commit

| Commit | Nội dung |
|---|---|
| `0b72c55` | `safeRedirect` chặn `/`, `\` mã hóa; thêm ca |
| `f6b546a` | Router, guard, layout, skip link, focus `<h1>`, 4 trang 404 / lỗi / phiên kết thúc / không đủ quyền, `tokens.css` |
| `6e76d8c` | S3 đăng nhập, đăng ký |
| `e14ccb8` | Lớp dữ liệu: catalog, `VisiblePoller`, băng dữ liệu cũ |
| `b43dc04` | S1 bản đồ, xếp hạng |
| `0aa81a1` | S2 chi tiết vùng, `MetricCard`, biểu đồ |
| `096069f` | Test bổ sung từ thử đột biến |

### 13.3 Test

**552 test, 19 file, tất cả xanh** (278 ở 2a, thêm 274); `vue-tsc` và `vite build` xanh.

Leaflet 1.9.4 **thật** chạy trong jsdom: test xác nhận `divIcon` nhận `HTMLElement` và gắn đúng node đó, `bindPopup` nhận `HTMLElement`, còn chuỗi thì thành markup thật (đó là lý do cấm chuỗi). Điểm **[chưa kiểm]** ở §6.2 nay đã rõ.

Tên vùng chứa `<img onerror>` ra văn bản ở popup, thuộc tính `title` của marker, danh sách xếp hạng, thẻ metric, popup điểm cháy.

### 13.4 Thử đột biến

SHA-256 của 79 file trong `src/` và `tests/` trước và sau: **không đổi**.

| | Số đột biến | Đỏ | Sống |
|---|---|---|---|
| M29 + N01–N90 | **91** | **91** | **0** |

Gồm mọi đột biến yêu cầu: bỏ requiresAuth, bỏ kiểm vai trò, bỏ chèn null, đổi 1,5×bucket, bỏ chọn màu chữ, `textContent` → `innerHTML`, bỏ lọc `aqi` null, đổi chiều sắp xếp, bỏ dừng khi `hidden`, bỏ hủy `AbortSignal` khi đổi route.

Lần chạy đầu có 6 sống, **đều do thiếu test** (không có cái nào tương đương), đã thêm test rồi chạy lại toàn bộ:

| Đột biến | Vấn đề | Test thêm |
|---|---|---|
| N06 cướp focus ở lần tải đầu | Test cũ gắn app sau điều hướng đầu, nên không có `<h1>` để cướp; và vị trí khởi tạo của router là `/` | Gắn app trước, vào thẳng `/other` |
| N11 phản ứng sự kiện của chính tab | Chưa kiểm | Đăng xuất / đổi người ở chính tab không điều hướng, không tải lại |
| N26 `Retry-After` thiếu | Trùng với chu kỳ 60 s | Chu kỳ 10 s, 429 không header vẫn chờ 60 s |
| N27 lên lịch khi đang ẩn | Chỉ lộ khi tab ẩn mà không có sự kiện | Đặt ẩn không phát sự kiện |
| N30 chồng request | Sự kiện đến giữa lúc tải chậm | Như mô tả |
| N82 `signIn` không kiểm hình dạng | Phản hồi thiếu hẳn `user` tình cờ gây lỗi khác | Phản hồi thiếu một phần |

**M26–M28 (poller thông báo) vẫn chưa chạy:** mã thuộc 2b-2. `VisiblePoller` ở đây là poller dữ liệu môi trường, đã có các đột biến riêng (N22–N30).

### 13.5 Bundle (sau `vite build`)

| Chunk | min | gzip |
|---|---|---|
| **JS ban đầu** (`index-*.js`, script duy nhất trong `index.html`) | 117,30 KB | **44,08 KB** |
| Leaflet (`RegionMap-*.js`) | 149,50 KB | 43,64 KB |
| uPlot (`TrendChart-*.js`) | 52,09 KB | 22,78 KB |
| `RegionView` | 7,73 KB | 3,23 KB |
| `MapView` | 4,39 KB | 1,99 KB |
| `ProblemMessage` (dùng chung) | 3,88 KB | 1,64 KB |
| `RegisterView` / `LoginView` / `usePolledResource` / `authForm` | 2,4–2,9 KB | 1,2–1,3 KB mỗi cái |

**Ngân sách JS ban đầu ≤ 80 KB gzip: đạt (44,08 KB).** Trang `/` tải thêm khoảng 49 KB gzip (`MapView`, `usePolledResource`, `ProblemMessage`, Leaflet); trang vùng khoảng 29 KB. Quét `dist/` không có `JWT_`, `INTERNAL_API`, `WAQI`, `ewr_`, `ewk_`.

### 13.6 Khác với thiết kế (đã chốt, chủ dự án duyệt 2026-11-09)

| Mục | Khác gì | Lý do |
|---|---|---|
| §3.1 | `useSession.ts` nằm ở `composables/`, không ở `auth/` | Thiết kế tự mâu thuẫn: §3.1 cấm `auth/` import Vue |
| §4.4 | Phiên hết trên trang cần đăng nhập → `/session-ended?redirect=`; trên trang công khai → băng thông báo, ở lại trang | Thiết kế ghi về `/login`; yêu cầu 2b-1 có trang "phiên kết thúc" riêng, còn dữ liệu công khai thì không cần đẩy người dùng đi |
| §1.1, §3.6 | Danh sách lọc `aqi` null **khỏi xếp hạng** nhưng vẫn liệt kê ở cuối, số thứ tự "—" | Yêu cầu vừa lọc vừa "đầy đủ 28 vùng"; hai điều chỉ đúng cùng lúc theo cách này |
| §3.7 | Băng "Data may be out of date" tính trên metric **có số đo** (metric chưa có số không tính) | Một metric chưa có dữ liệu không nên làm băng biến mất |
| §4.5 | Email sau đăng ký qua history state, không qua URL | URL nằm trong lịch sử trình duyệt và log |
| Leaflet | `vite.config.ts` alias `leaflet` sang bản ESM của gói | Bản UMD không dùng được named import khi test trên Node |
| Quét mã | Thêm quy tắc cấm chuỗi vào `divIcon({html})`, `bindPopup`, `bindTooltip`, `setPopupContent`; mở rộng "không import Vue" sang `data/`, `chart/`, `map/` | Bổ sung |
| Form | Ô trống và mật khẩu dưới 15 ký tự chặn ở client, không gọi server | Không tốn lượt `auth-strict`; server vẫn là bên quyết định |
| Header | Có nút Sign out ngay từ giờ | Cần để dùng được trước khi có S6 |

### 13.7 Vẫn **[chưa kiểm]**

- **uPlot chưa từng vẽ thật:** jsdom không có canvas nên test giả lập uPlot; mới kiểm dữ liệu và tùy chọn truyền vào, chưa kiểm dải min–max, ngắt đoạn, trục thời gian trên màn hình.
- **Leaflet chỉ chạy không có bố cục:** chưa kiểm tile thật, kích thước, animation `flyTo`, bàn phím trên marker, Referer với OSM.
- **CSP (B12):** chưa áp, chưa kiểm Leaflet / uPlot / bản đồ dưới CSP. Theo quyết định ở §10, hỏng thì DỪNG và báo.
- **Mọi hành vi trình duyệt:** focus, skip link, `prefers-reduced-motion`, `visibilitychange`, CORS, Web Locks; responsive 820 px mới có CSS, chưa xem.
- **API thật:** toàn bộ dùng fixture từ handoff, chưa gọi 25 route thật từ code này.
- **Luồng chưa làm:** M26–M28, S4–S8, Docker.

---

## 14. Kết quả Bước 2b-2 (2026-11-09)

S4–S8, poller thông báo, Dockerfile + nginx + compose (chưa build), spec e2e B1–B15 (chưa chạy). **Chưa có gì chạy trên trình duyệt thật hay container.**

### 14.1 Commit

| Commit | Nội dung |
|---|---|
| `9bb5ab9` | Ghi các điểm lệch §13.6 là đã chốt |
| `686c770` | S4 đăng ký nhận cảnh báo |
| `c93e38c` | S5 hộp thư, poller, huy hiệu |
| `ba582e9` | S6 tài khoản, S7 API key, S8 quản trị |
| `1696811` | Dockerfile, nginx, compose, `.env.example` (một commit, chưa build) |
| `f8646af` | `playwright.config.ts`, spec B1–B15 |
| `8cd8073` | Test bổ sung từ thử đột biến, xóa mã chết |

### 14.2 Test

**751 test, 25 file, tất cả xanh** (552 ở 2b-1, thêm 199); `vue-tsc` và `vite build` xanh.

Poller được test với nhiều tab giả (`FakeLockManager`, `FakeBroadcastChannel`, đồng hồ giả, `FakeStorage`). API key có test chứng minh: khóa không có trong DOM, `localStorage`, `sessionStorage`, URL, history state, `console` sau khi rời trang, và biến giữ khóa đã về `null`.

### 14.3 Thử đột biến

SHA-256 của 104 file trong `src/`, `tests/`, `nginx/` và `Dockerfile` trước và sau: **không đổi**.

| | Số đột biến | Đỏ | Sống |
|---|---|---|---|
| M26, M27, M27b, M28 | 4 | 4 | 0 |
| Mới (P, L, T, UU, UB, UI, NV, SF, SV, AV, AK, AD, W, S, FB, R, HD, NG, DK, Q) | 85 | 85 | 0 |
| **Tổng** | **89** | **89** | **0** |

Gồm mọi đột biến yêu cầu: upTo lấy sai, bỏ xóa cache khi đổi user, bỏ aria-live có điều kiện, lưu API key vào storage, không xóa key khi rời trang, bỏ lùi thăm dò, bỏ jitter, đổi 60 s, bỏ "1000+". Với 2a và 2b-1, cả M01–M30 nay đã chạy đủ.

Lần chạy đầu có 91 đột biến, 6 sống:

| Đột biến | Kết luận | Xử lý |
|---|---|---|
| P11 không phát số sau khi thăm dò | Thiếu test: tab mới nhận qua `hello` che mất | Thêm: lần thăm dò sau vẫn tới tab khác |
| P13 429 tính như lỗi mạng | Thiếu test: lần đầu trùng 60 s | Thêm: 429 liên tiếp không giãn thời gian chờ |
| P16 thành công không reset | Thiếu test: chỉ lộ ở lỗi kế tiếp | Thêm: sau thành công, lỗi tiếp theo là lỗi thứ nhất |
| L07 xin khóa hai lần | Thiếu test | Thêm: vẫn hủy được yêu cầu đang chờ |
| P14 lên lịch khi không còn đại diện | **Mã chết**: dừng hoặc mất vai trò đều hủy request, nên tới đó điều kiện luôn đúng | Xóa điều kiện, bỏ đột biến |
| AD2 không trả ô chọn về giá trị cũ | **Mã chết**: Vue gán lại `value` mỗi lần render | Xóa dòng, bỏ đột biến; test "trả ô chọn về" vẫn còn |

### 14.4 Lỗi thật test đã bắt được

**Poller gọi mạng liên tục khi không có `localStorage`** (chế độ riêng tư, storage bị chặn): nhịp chỉ lưu ở `localStorage`, nên `due` luôn ở quá khứ và poller lặp không nghỉ. Test làm tiến trình hết bộ nhớ, nhờ vậy phát hiện. Đã thêm mốc trong bộ nhớ.

### 14.5 Bundle (sau `vite build`)

| Chunk | min | gzip |
|---|---|---|
| Entry `index-*.js` | 69,88 KB | 24,47 KB |
| Vue runtime (`_plugin-vue_export-helper-*.js`, entry import tĩnh) | 60,47 KB | 23,76 KB |
| **JS ban đầu (hai chunk trên)** | **130,35 KB** | **48,23 KB** |
| Leaflet (`RegionMap`) | 149,56 KB | 43,67 KB |
| uPlot (`TrendChart`) | 52,11 KB | 22,79 KB |
| `RegionView` | 7,49 KB | 3,15 KB |
| `AccountView` (gồm API key) | 6,89 KB | 2,51 KB |
| `SubscriptionsView` | 6,43 KB | 2,65 KB |
| `AdminUsersView` | 5,30 KB | 2,18 KB |
| `NotificationsView` | 3,51 KB | 1,60 KB |

**Ngân sách JS ban đầu ≤ 80 KB gzip: đạt (48,23 KB).** Hộp thư, admin, tài khoản là chunk lazy riêng. Quét `dist/` không có `JWT_`, `INTERNAL_API`, `WAQI`, `ewr_`, `ewk_`.

### 14.6 Docker và compose (chưa build)

- `docker manifest inspect` xác nhận hai tag tồn tại: `node:24.16.0-alpine3.24`, `nginxinc/nginx-unprivileged:1.30.6-alpine3.24`.
- Cú pháp `docker-compose.yml` kiểm bằng bộ phân tích YAML có sẵn trong `playwright-core` (không thêm package, không dùng `docker compose config`): hợp lệ, có đủ 10 service.
- Nội dung Dockerfile, nginx, compose, `.env.example` có test đọc cấu hình; **chưa build, chưa chạy nginx**, nên chưa biết file `include` hay `sed` có chạy đúng không.
- Không sửa mã Gateway; `GATEWAY_CORS_ORIGIN` giữ mặc định.

### 14.7 Spec e2e (chưa chạy)

17 test trong 15 file, mỗi file ghi tiêu chí đạt, dữ liệu `@test.invalid` và cách dọn (`e2e/README.md`). **Chỉ kiểm bằng `vue-tsc` và `playwright test --list`.** Khi chạy thật có thể phải chỉnh. `setHidden` chỉ mô phỏng: Playwright không ẩn được tab thật. B15 không có đúng / sai, chỉ ghi kết quả theo tiêu chí đặt trước. B7 cần Identity tạm, B15 cần nâng `GATEWAY_RATE_ACCOUNT`.

### 14.8 Khác với thiết kế

| Mục | Khác gì | Lý do |
|---|---|---|
| §5.1 | Thêm tin `hello` trên `ew-unread`: tab mới hỏi, tab đại diện trả số | Không thì tab mới không có huy hiệu tới 60 s |
| §5.1 | Tin số kèm `userId`, tab khác người bỏ qua | Không cho số của người này lọt sang người kia |
| §5.2 | Có thêm mốc thăm dò trong bộ nhớ | Lỗi ở §14.4 |
| §4.5 | Khi đổi người hoặc đăng xuất, xóa thêm `ew.unread.lastPollAt` | Người mới không phải chờ chu kỳ của người cũ |
| §5.2 | **Đã thay bằng quyết định mới (chủ dự án, 2026-11-09):** số tăng khi đang ở hộp thư KHÔNG tự tải lại. Hiện nút "N new notifications — Refresh" trong vùng `aria-live="polite"`; danh sách, các trang đã "Load more", vị trí cuộn và focus chỉ đổi khi người dùng bấm | Bản trước tự tải lại trang đầu nên làm mất các trang đã mở |
| §3.1 | `e2e/env.d.ts` tự khai báo phần Node cần dùng | Không có `@types/node` trong danh sách duyệt |
| Quét mã | Thêm quy tắc cấm `console.*` trong `src/`; "không import Vue" mở rộng sang `notifications/` | Bổ sung cho quy tắc không log khóa |
| S8 | Dòng của chính mình và của admin hiện "Server only" | Chỉ là gợi ý; lỗi 409 từ server vẫn được xử lý và có test |

### 14.9 Vẫn **[chưa kiểm]**

- **CSP (B12), điều kiện của Q9:** chưa áp, chưa chạy nginx. Hỏng Leaflet / uPlot thì DỪNG và báo, không tự nới.
- **Container:** Dockerfile, `sed` CSP, `include`, không root, SPA fallback, `/health`, ảnh hưởng ổ C. Bạn đã nhận dọn ổ C trước 3a; hiện còn 5,9 GB.
- **`npm ci` trong image** chưa chạy trên Alpine.
- **Toàn bộ e2e B1–B15**, kể cả Web Locks, BroadcastChannel, CORS POST, N4 và 25 route thật.
- **uPlot chưa vẽ thật**, Leaflet chưa có bố cục, tile OSM với Referer `localhost`.
- **`FakeIdentity` chưa đối chiếu service thật.**
- **Firefox, Safari:** không có trên máy.

---

## 15. Kết quả Bước 3a (2026-11-09)

Build và chạy chỉ image frontend. **Chưa chạy e2e, chưa mở trình duyệt, chưa gọi Gateway từ frontend.** CSP mới được đọc từ header, chưa được trình duyệt áp (B12 ở 3b).

### 15.1 Commit sửa nhỏ trước 3a

`cb0bc2f`: hộp thư không tự thu lại khi số chưa đọc tăng; hiện nút "N new notifications — Refresh" trong vùng `aria-live="polite"`, danh sách chỉ đổi khi người dùng bấm (§14.8). **763 test xanh** (751 + 12). 11 đột biến, 11 đỏ (tự thu lại, không có `aria-live`, nút không làm mới, đếm sai N theo 4 cách, không xóa nút, không chuyển focus, sai số nhiều, không hiện nút); SHA-256 không đổi.

### 15.2 Baseline trước 3a

| Hạng mục | Giá trị |
|---|---|
| Container | Chỉ `postgres` chạy; 8 container còn lại đã dừng |
| Ổ C | 6,18 GB (trên ngưỡng 5,6) |
| `docker system df` | Images 9 / 1,945 GB; Containers 9; Volumes 2 / 437,7 MB; Build cache 19 / 676,3 MB |
| `identity_db` | 0 user, 0 subscription, 0 refresh token, 0 API key, 0 throttle |
| `notification_db` | 0 thông báo, 0 delivery, 0 sync state, 3 subscription (0 bật) |
| `alert_db` | 3 / 3 / 364 |
| `environmental_db` | 3276 dòng, mới nhất 2026-11-07 13:53:21 |
| Queue RabbitMQ | **Không đọc được:** RabbitMQ đang dừng, và 3a không chạm service khác |

Bốn database sau 3a: **không đổi**.

### 15.3 Build

| Hạng mục | Giá trị |
|---|---|
| Lệnh | `docker compose build frontend`, không đụng image khác |
| Thời gian | 62 s |
| `npm ci --ignore-scripts` trên Alpine | **Chạy được**: 128 package, 21 s |
| Image | `envirowatch-frontend:latest`, **90,8 MB**, **12 layer**, `USER 101`, `EXPOSE 8080` |
| Ổ C trước / sau build | 6,181 / 6,181 GB |
| `docker system df` sau | Images 2,036 GB (+91 MB), Build cache 1,191 GB (+515 MB) |

### 15.4 Container

| Kiểm tra | Kết quả |
|---|---|
| Tiến trình | uid 101 (`nginx`), không root, nghe 8080 |
| `GET /` | 200 |
| `GET /regions/xyz` | 200, thân giống hệt `index.html` |
| `GET /health` | 200 |
| `GET /assets/nope.js` | 404, không phải `index.html` |
| CSP | **10 / 10 chỉ thị khớp §6.1**, không có chỉ thị thừa, không có `unsafe-` |
| `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy` | Đúng trên 6 đường đã thử, kể cả 404. `Referrer-Policy` = `strict-origin-when-cross-origin` |
| Cache | `index.html` và route SPA `no-cache`; asset có hash `immutable`; `/health` `no-store` |
| Nguồn duy nhất của origin | `connect-src` = `http://localhost:5000`, bundle chứa đúng giá trị đó 1 lần; log build cho thấy cả bước kiểm và bước `sed` dùng cùng ARG |
| Đối chứng ARG | Build thử trong `.tmp/` với `VITE_API_BASE_URL=http://api.invalid:1234`: bundle có giá trị mới 1 lần, giá trị mặc định 0 lần; `sed` cho `connect-src` tương ứng. `__API_ORIGIN__` còn lại trong image: 0 |
| Restart ×2 | Đều 200 |
| Log | 0 `[emerg]`, `[alert]`, `[crit]`, `[error]`, `[warn]` |

### 15.5 Quét bí mật

| Quét | Image | Đối chứng (bản sao trong `.tmp/`, chèn chuỗi thử) |
|---|---|---|
| `JWT_` | 0 | 4 |
| `INTERNAL_API` | 0 | 2 |
| `WAQI` | 0 | 2 |
| `eyJ` | 0 | 1 |
| `ewr_` | 0 | 1 |
| `ewk_` | 0 | 1 |
| 39 tên biến của `.env.example` | 0 | 39 / 39 |
| File `.env*` trong toàn image | 0 | 1 |
| `*.map` | 0 | 1 |

Tầng build không có trong image: `/app` không tồn tại, không có `node`, `npm`.

### 15.6 Bundle trong image

JS ban đầu (entry và chunk `modulepreload`): 130,37 KB, **47,68 KB gzip** (zlib mức 9) so với 48,23 KB `vite build` báo ở 2b-2. Chênh là do cách đo và thay đổi nhỏ của commit `cb0bc2f`.

### 15.7 Rò rỉ log

Log của container frontend (219 dòng, gồm các URL `/login?redirect=...`, `/session-ended?redirect=...`):

| | Email | `eyJ` | `ewr_` | `ewk_` | `password=` | `redirect=` nhạy cảm |
|---|---|---|---|---|---|---|
| Container thật | 0 | 0 | 0 | 0 | 0 | 0 (có 2 `redirect=`, chỉ là đường dẫn) |
| Đối chứng (container tạm, cổng 5199, đã tự xóa) | 1 | 1 | 1 | 1 | 1 | 1 |

Đối chứng cho thấy nginx **có** ghi query string vào log; vì vậy thiết kế không đưa email hay token lên URL. Log của container thật không bị bẩn bởi chuỗi đối chứng.

### 15.8 Trái dự đoán

1. **nginx không nén.** JS đi trên đường truyền là bản gốc: entry 69.896 byte, không có `Content-Encoding`. JS ban đầu thực tế khoảng **130 KB**, không phải 48 KB. Ngân sách 80 KB gzip đạt theo cách đo, nhưng trình duyệt chưa nhận được lợi ích đó. **Đã xử lý, xem §15.11.**
2. **Ổ C không đổi** dù dự đoán mất khoảng 550 MB. Dữ liệu tăng nằm trong ổ ảo của Docker, vốn còn chỗ trống, nên không hiện ra ở ổ C; `docker system df` tăng khoảng 606 MB. Build tiếp có thể làm ổ ảo phình và ổ C giảm đột ngột.
3. **`/nope.js` ở gốc trả 200 `index.html`.** Chỉ `/assets/*` có `=404`. File thiếu có đuôi ở gốc rơi vào SPA fallback. Hiện vô hại vì mọi file build đều nằm trong `/assets/`.
4. **Image 90,8 MB**, lớn hơn ước lượng 65 MB ở §7.4.
5. Log có một dòng thông tin `10-listen-on-ipv6-by-default.sh: info: can not modify /etc/nginx/conf.d/default.conf`: vô hại, do file cấu hình của dự án thay file mặc định.

### 15.9 Trạng thái cuối

Ổ C: **6,18 GB**. `envirowatch-frontend` **đang chạy** ở cổng 5173 cho 3b; `envirowatch-postgres` **đang chạy**. Đã dừng: `gateway`, `identity-api`, `environmental-api`, `notification-worker`, `ingestion-worker`, `alert-worker`, `rabbitmq`, `mailhog`. Không recreate container nào khác, không prune.

### 15.10 Vẫn **[chưa kiểm]**

CSP do trình duyệt áp (B12, điều kiện của Q9); toàn bộ e2e B1–B15; uPlot vẽ thật; Leaflet có bố cục; tile OSM; `FakeIdentity` so với service thật; queue RabbitMQ.

### 15.11 Bổ sung trước 3b: nén gzip

`default.conf` bật `gzip on`, `gzip_vary on`, `gzip_min_length 1024`, `gzip_types` cho CSS, JS, JSON, SVG (`text/html` luôn được nén khi `gzip on`, liệt kê lại sẽ bị nginx cảnh báo). Build lại chỉ image frontend (12 s), recreate chỉ `frontend`.

| Kiểm tra | Kết quả |
|---|---|
| Gửi `Accept-Encoding: gzip` | `Content-Encoding: gzip`, `Vary: Accept-Encoding` |
| Không gửi | Không nén |
| 6 đường của 3a, cả có và không gửi `Accept-Encoding` (12 lượt) | CSP, nosniff, X-Frame-Options, Referrer-Policy, cache header đầy đủ; 0 sai |
| JS ban đầu trên đường truyền | Không gzip 130,37 KB; **có gzip 47,65 KB** |
| `index.html` (489 byte) | Không nén vì dưới `gzip_min_length` |
| Log nginx | 0 dòng warn trở lên |

## 16. Kết quả Bước 3b (2026-11-09)

Trình duyệt thật (Playwright 1.64.1, headless, `channel` msedge và chrome), gọi Gateway thật qua image frontend đã bật gzip (`cbf16ec`). Spec bổ sung ở `900b544`. Không sửa mã ứng dụng ở bước này.

### 16.1 Tóm tắt

- **B12 trượt ở lần chạy đầu (§16.4), đã đạt sau quyết định chọn hướng (b) (§16.11).** Leaflet vi phạm `img-src` trên màn hình bản đồ; 8 màn hình còn lại 0 vi phạm. Điều kiện Q9 đạt sau khi sửa.
- B1–B11, B13–B15 đạt trên cả Edge và Chrome, với một ngoại lệ về cấu hình: token 60 s làm B4 và B7 vượt số lần làm mới (§16.5).
- 25 route thật khớp fixture, 0 lệch khóa; `FakeIdentity` khớp Identity thật về xoay và dùng lại token.
- N4 **bác bỏ** trên cả hai trình duyệt (chênh trung vị 0,35 ms).
- Rò rỉ log 0 ở cả 4 service, có đối chứng dương. Bốn database và queue về đúng baseline.

### 16.2 Baseline (bật rabbitmq trước, chỉ đọc)

| Hạng mục | Giá trị |
|---|---|
| Ổ C | 6,175 GB |
| Queue (số message) | `alert-measurement-recorded` 0, `environmental-measurement-recorded` 0, `notification-alerts` 0, `notification-alerts_error` **1**, `notification-user-subscriptions` 0 |
| MailHog | 0 mail |
| `identity_db` | `SchemaMarkers` 0, `api_keys` 0, `login_throttle` 0, `refresh_tokens` 0, `subscriptions` 0, `users` 0 |
| `notification_db` | `SchemaMarkers` 0, `notification_deliveries` 0, `notifications` 0, `subscription_sync_state` 0, `subscriptions` 3 (seed, `enabled=false`) |
| `alert_db` | `SchemaMarkers` 0, `active_alerts` 3, `alert_events` 3, `region_readings` 364 |
| `environmental_db` | `SchemaMarkers` 0, `readings` 3276, mới nhất 2026-11-07 13:53:21 UTC |
| Container trước 3b | chỉ `postgres` + `frontend` |

Không bật ingestion / alert, không build mới, không recreate postgres. Lượt chức năng dùng `GATEWAY_RATE_*` nâng qua biến shell; B3, B10, B13 chạy ở hạn mức mặc định (`Account=120` đã kiểm trong container).

### 16.3 Kết quả theo ID

| ID | Nội dung | Edge | Chrome | Số đo |
|---|---|---|---|---|
| B1 | CORS POST có Authorization + JSON | Đạt | Đạt | preflight thật |
| B2 | CORS GET / PUT / PATCH / DELETE | Đạt | Đạt | |
| B3 | JS đọc `Retry-After`, `X-Request-Id` | Đạt | Đạt | `Retry-After` = 60 |
| B4 | Refresh đa tab | Đạt* | Đạt* | 1 POST ở token 15 phút và 90 s; **5 POST ở token 60 s** (§16.5) |
| B5 | Đóng tab giữ khóa | Đạt | Đạt | token 15 phút và 60 s |
| B6 | Không có Web Locks (lease) | Đạt | Đạt | |
| B7 | Token hết hạn thật | Đạt* | Đạt* | 1 POST ở token 90 s; **2 POST ở token 60 s** (§16.5) |
| B8 | Dùng lại refresh token | Đạt | Đạt | phiên kết thúc sạch |
| B9 | Phiên đa tab (đăng xuất, đổi người) | Đạt | Đạt | |
| B10 | Hai loại 429 trên giao diện | Đạt (sau hoàn thiện) | Đạt (sau hoàn thiện) | lần đầu spec chưa kiểm số đếm ngược; số đo mới ở §16.11 |
| B11 | Thăm dò 3 tab | Đạt | Đạt | 2 lần / 130 s; ẩn hết: 0 thêm trong 130 s; hiện lại: 3 |
| B12 | CSP mọi màn hình | Trượt → **Đạt** | Trượt → **Đạt** | trước sửa 55 / 48 vi phạm, chỉ ở `/` (§16.4); sau sửa 0 / 0 (§16.11) |
| B13 | Tile OSM | Đạt | Đạt | 12/12 tile 200; Referer `http://localhost:5173/` |
| B14 | Luồng chính bằng bàn phím | Đạt | Đạt | |
| B15 | N4 | Bác bỏ | Bác bỏ | §16.6 |

### 16.4 Kiểm tra bổ sung

**B12: CSP (TRƯỢT).** Listener `securitypolicyviolation` + console trên 9 màn hình:

| Màn hình | Edge | Chrome |
|---|---|---|
| `/` (bản đồ, hai lớp phủ, popup) | **55** | **48** |
| `/regions/hanoi`, `/login`, `/register`, 404, `/subscriptions`, `/notifications`, `/account`, `/admin/users` | 0 | 0 |

Cả 55 và 48 đều cùng một loại, nguyên văn ở console: `Loading the image 'data:image/gif;base64,R0lGODlhAQABAAD/ACwAAAAAAQABAAACADs=' violates the following Content Security Policy directive: "img-src 'self' https://tile.openstreetmap.org". The action has been blocked.` Không có lỗi console nào khác.

Nguyên nhân (đọc mã Leaflet 1.9.4, `TileLayer.js` dòng 249 và 269): khi hủy hoặc gỡ tile, Leaflet gán `Util.emptyImageUrl` (GIF `data:`) vào `src` để hủy tải. Script chẩn đoán đo được:

| Giai đoạn | Vi phạm | Tile tải xong / hỏng |
|---|---|---|
| Sau tải trang, không thao tác | 0 | 11 / 1 (Edge), 12 / 0 (Chrome) |
| Sau mở popup (bản đồ tự cuộn) | 52 | 20 / 0 |
| Sau zoom | 72 | 12 / 0 |

Bản đồ vẫn hiển thị đúng (ảnh chụp không thấy tile hỏng), nhưng tiêu chí 0 vi phạm không đạt. **Chưa đo** việc gán bị CSP chặn có còn hủy được request đang tải hay không. Tile hỏng duy nhất ở Edge lúc đầu không lặp lại, chưa rõ nguyên nhân.

Các hướng đã cân nhắc (**đã chọn (b)**, lý do ở §6.1 và §16.11):

| Hướng | Được | Mất |
|---|---|---|
| (a) Lớp con `TileLayer` ghi đè hai chỗ gán, dùng `src = ''` | Giữ nguyên CSP §6.1 | Dựa vào phương thức riêng của Leaflet (đã ghim 1.9.4), cần test |
| (b) Thêm `data:` vào `img-src` | Một dòng | Nới CSP cho mọi ảnh `data:` (không có cách cho phép riêng một URI) |
| (c) Chấp nhận vi phạm | Không đổi gì | Console ồn, B12 và điều kiện Q9 không đạt |

Hướng (a) bị bỏ vì dựa vào hai hàm nội bộ của Leaflet và hành vi hủy request chưa đo.

**B16: 25 route.** Đủ 25/25 route, 31 lần so, **0 lệch** tập khóa JSON và mã trạng thái so với `tests/fixtures/handoff.ts` trên cả hai trình duyệt, gồm ProblemDetails của service và Gateway. Admin: tài khoản `@test.invalid` được cấp bằng CLI và thu hồi trong `finally`; kiểm trong DB trước khi dọn: 0 tài khoản thử còn vai trò admin. `FakeIdentity` khớp service thật: tập khóa khi login và refresh, 401 + cùng `type` khi dùng lại, token kế tiếp cũng 401, access token bị thu hồi ngay.

**B17: uPlot.** Canvas 1110 × 280, có pixel vẽ. Dữ liệu thật: **không tìm được khoảng trống**, vì cả 9 chu kỳ đều nằm trong giờ 2026-11-07 13:00 UTC (252 mẫu `aqi` / 28 vùng), biểu đồ 7 ngày chỉ là một cụm 7 cột pixel. Vì vậy dải và ngắt đoạn được kiểm bằng uPlot thật với phản hồi R4 giả lập tại tầng route:

| Chuỗi | Cột có đường | Pixel dải | Lỗ dài nhất / khoảng |
|---|---|---|---|
| Liên tục 24 giờ | 1012 | 95 215 | 0 / 1011 |
| Thiếu 8 giờ | 626 | 57 910 | 386 / 1011 |

Số đo giống hệt nhau trên Edge và Chrome. Nút "View as table" cho 24 dòng.

**B18: Leaflet.** Container 738 × 520; 28 marker; danh sách 28 liên kết; marker nhận focus và Enter mở popup; lớp gió cho 28 mũi tên, `aria-pressed` đúng.

### 16.5 B4, B5, B7 với Identity tạm

Identity tạm bằng `docker compose run -d --no-deps --use-aliases -e Jwt__AccessTokenLifetime=...`, không đổi `.env`. Đếm ở tầng route của trình duyệt và đối chiếu dòng `POST id-refresh` trong log Gateway.

| Thời hạn token | Spec | Trình duyệt | Log Gateway | Kết quả |
|---|---|---|---|---|
| 15 phút (thường) | B4 | 1 | | Đạt |
| 60 s | B4 | **5** | 6 (cả đăng nhập, mở tab) | Trượt |
| 60 s | B5 | | | Đạt |
| 60 s | B7 | **2** | 4 | Trượt ở số lần; thao tác vẫn thành công |
| 90 s (đối chứng) | B4 | 1 | 1 | Đạt |
| 90 s (đối chứng) | B7 | 1 | 1 | Đạt |

Hai trình duyệt cho số giống nhau. Đây là hệ quả cấu hình đã dự đoán, không phải lỗi đa tab: `PROACTIVE_WINDOW_MS` = 60 s không nhỏ hơn thời hạn 60 s, nên token vừa cấp đã nằm trong cửa sổ làm mới và mỗi yêu cầu đều làm mới. Các lần làm mới vẫn nối tiếp nhau đúng, phiên không bị kết thúc. Với 15 phút mặc định không xảy ra; nếu sau này giảm thời hạn access token xuống ≤ 60 s thì phải đổi cửa sổ. Spec B7 đã ghi rõ dùng 90 s.

### 16.6 B15: N4 theo giao thức §8.3

n = 150 mỗi nhóm, tiêu chí đặt trước (≥ 30 ms xác nhận, < 10 ms bác bỏ):

| Trình duyệt | Trung vị POST | Trung vị GET | Chênh | Kết luận |
|---|---|---|---|---|
| Edge | 4,65 ms | 4,30 ms | 0,35 ms | **Bác bỏ** |
| Chrome | 4,60 ms | 4,25 ms | 0,35 ms | **Bác bỏ** |

Khoảng 51 ms của N4 không xuất hiện trên trình duyệt thật ở localhost.

### 16.7 Rò rỉ log (đếm trong container, chỉ in số)

Mẫu: JWT, refresh token, API key đầy đủ, email `@test.invalid`, mật khẩu thử, khóa ký, khóa nội bộ. Mỗi lần đếm đều chèn một dòng đối chứng cho từng mẫu và mẫu đó phải tăng đúng 1.

| Container | Dòng log | Mọi mẫu | Đối chứng |
|---|---|---|---|
| `identity-api` | 872 | 0 | 1 mỗi mẫu |
| Identity tạm 60 s / 90 s (đếm trước khi xóa) | 34 / 25 | 0 | 1 mỗi mẫu |
| `gateway` hạn mức nâng (đếm trước khi recreate) | 1499 | 0 | 1 mỗi mẫu |
| `gateway` hạn mức mặc định | 129 | 0 | 1 mỗi mẫu |
| `notification-worker` | 287 | 0 | 1 mỗi mẫu (không có khóa nội bộ) |
| `frontend` | 1300 | 0 | 1 mỗi mẫu (không có khóa nào) |

### 16.8 Điểm trái dự đoán và lỗi thật

| # | Nội dung | Loại | Trạng thái |
|---|---|---|---|
| 1 | Leaflet gán ảnh `data:` khi hủy tile, vi phạm `img-src` | **Lỗi thật**, thiết kế §6.1 không lường trước | Đã sửa bằng hướng (b), `77cad1a` |
| 2 | Token ≤ 60 s làm mới ở mọi yêu cầu | Hệ quả cấu hình, không xảy ra ở mặc định | Ghi nhận |
| 3 | Spec B10 không kiểm số đếm ngược trên trình duyệt | Thiếu sót của spec | Đã hoàn thiện, §16.11 |
| 4 | Dữ liệu `readings` chỉ nằm trong một giờ, không có khoảng trống thật | Giới hạn dữ liệu | Đã giả lập R4 |
| 5 | Một tile hỏng ở Edge trong lần chẩn đoán đầu | Chưa rõ, không lặp lại | Ghi nhận |

Ảnh chụp lỗi và log ở `.tmp/e2e-edge1`, `.tmp/e2e-chr1`, `.tmp/e2e-short-*`.

### 16.9 Dọn và trạng thái cuối

Số dòng in trước khi xóa, điều kiện là `@test.invalid` hoặc `user_id` của các tài khoản đó:

| Bảng | Xóa |
|---|---|
| `identity_db.users` (cascade `subscriptions` 2, `refresh_tokens` 89, `api_keys` 2) | 47 |
| `identity_db.login_throttle` (theo SHA-256 email) | 4 |
| `notification_db.notification_deliveries` / `notifications` | 7 / 7 |
| `notification_db.subscriptions` (không chạm seed) / `subscription_sync_state` | 4 / 47 |
| MailHog (theo ID, mọi người nhận `test.invalid`) | 4 |

Sau dọn, số dòng từng bảng ở bốn database **giống hệt baseline** §16.2 (seed 3 dòng vẫn `enabled=false`, `readings` mới nhất không đổi); queue giống baseline, `notification-alerts_error` vẫn 1; MailHog 0.

Trạng thái cuối: chỉ `postgres` và `frontend` chạy; các service khác đã dừng, service trước RabbitMQ. Không `down -v`, không prune, không đổi `.env`. Ổ C: 6,175 GB trước, 6,155 GB sau, không xuống dưới 5 GB. Frontend vẫn 764 test xanh.

### 16.10 Còn [chưa kiểm]

- Gán `data:` bị CSP chặn có còn hủy được request tile đang tải hay không.
- Tab bị ẩn thật: `setHidden` ở B7, B11 chỉ là mô phỏng.
- Khoảng trống trong dữ liệu thật của biểu đồ (§16.4, B17).
- Mức N4 ngoài localhost; §16.6 chỉ đo trên một máy.
- Trình duyệt có giao diện (mọi lượt đều headless), Firefox và Safari.

### 16.11 Sau quyết định B12 (2026-11-09)

**Quyết định:** chọn hướng (b). Chỉ đổi `img-src` thành `'self' data: https://tile.openstreetmap.org` (`frontend/nginx/security-headers.conf`, file được `default.conf` include). Lý do: `data:` trong `img-src` không cho chạy script và không có đường ra mạng (việc gửi dữ liệu ra ngoài vẫn bị `connect-src` chặn), nên điều kiện Q9 (CSP vẫn chặn XSS đọc token) còn nguyên; hướng (a) dựa vào hai hàm nội bộ Leaflet và hành vi hủy request chưa đo.

**Test đọc cấu hình:** thêm 2 test (`img-src` đúng ba nguồn, không có `https:` trần, `http:`, `*`; chín chỉ thị còn lại không đổi). 766 test xanh. Thử đột biến 8/8 đỏ: thêm `https:`, `*`, nguồn lạ, bỏ `data:`, `data:` trong `script-src` / `connect-src`, nới `style-src`, `default-src`.

**Image và header:** build lại chỉ image `frontend`, recreate chỉ `frontend`. CSP sống khớp §6.1 đủ 10 chỉ thị; 6 đường × có / không `Accept-Encoding` = 12 lượt, 0 sai (kể cả 404); gzip giữ nguyên (entry 24.197 byte gzip, 69.896 plain; JS ban đầu 47,65 KB gzip). Trong container: chuỗi CSP mới có ở `/`, `/regions/xyz`, `/health`, `/nope.js`, `/assets/nope.js`.

**B12 làm lại.** Ở `/` gồm 22 thao tác: tải, kéo 3 lần, zoom vào 4 và ra 6 mức bằng nút, 4 lần lăn chuột, đổi 3 kích thước cửa sổ, bật / tắt từng lớp điểm cháy và hướng gió, mở popup.

| | Edge | Chrome |
|---|---|---|
| Vi phạm `securitypolicyviolation`, 9 màn hình | **0** | **0** |
| Lỗi CSP ở console / lỗi console khác | 0 / 0 | 0 / 0 |
| Lần Leaflet gán ảnh `data:` (chứng minh đường cũ có chạy) | 264 | 258 |
| Tile tải xong / tổng lúc cuối | 20 / 20 | 20 / 20 |
| Đối chứng dương: ảnh `https://blocked.invalid` bị chặn và bị đếm | có | có |

**B10 hoàn thiện** (hạn mức mặc định, đếm bằng `context.route`, số đếm lấy trực tiếp trên giao diện):

| Kiểm tra | Edge | Chrome |
|---|---|---|
| too-many-attempts ở `/login`: `Retry-After` | 60 | 60 |
| Số hiện lúc 0 / 3 / 6 / 9 s | 60 / 57 / 55 / 52 | 60 / 58 / 55 / 52 |
| Nút khóa; Enter không gửi; POST trong lúc khóa | có; có; 1 (chỉ lần bị chặn) | có; có; 1 |
| Hết hạn: nút mở, không tự gửi; bấm lại vào được | có; POST thứ 2 | có; POST thứ 2 |
| too-many-requests, route `account` (Save name): hết hạn mức sau | 119 lần gọi | 119 lần gọi |
| `Retry-After` | 60 | 60 |
| Số hiện lúc 0 / 3 / 6 / 9 s | 60 / 58 / 55 / 52 | 60 / 58 / 55 / 52 |
| Request `account` (`/me`, `/notifications`) trong lúc chặn | **0** | **0** |
| Hết hạn: nút mở, lưu thành công | PATCH thứ 2 | PATCH thứ 2 |
| too-many-requests ở `/login`: câu riêng, có đếm ngược, nút khóa | có | có |

Chênh giữa số hiện và thời gian thật đều ≤ 1,2 s (đồng hồ của test và bộ đếm 1 s của trang không đồng pha, nên có mẫu 57 có mẫu 58).

Giới hạn: comment `frontend/vite.config.ts:18` ("CSP img-src khong co data:") nay đã cũ; chưa sửa vì ngoài phạm vi được giao.

## 17. Kết quả Bước 3c (2026-11-09)

Kịch bản người dùng trong trình duyệt thật (Playwright, Edge, headless), gọi Gateway thật, sau quyết định B12 (§16.11). Hạn mức Gateway nâng qua biến shell cho lượt chức năng. Không sửa mã ứng dụng ở bước này. Spec: `e2e/c01-journey`, `c03-new-before-first-poll`, `c04-accounts`, `c06-anonymous`.

### 17.1 Tóm tắt

- **Đạt:** cả 9 mục trừ một khoảng hở ở mục 3.
- **Một lỗi thật, đã sửa (§17.5, §17.10):** thông báo đến trong khoảng giữa lúc tải đầy đủ trang hộp thư và lần thăm dò đầu tiên thì không có nút "N new notifications — Refresh". Spec `c03` nay xanh trên Edge và Chrome.
- Bốn database và queue về đúng baseline (so `diff` giống hệt), rò rỉ log 0 có đối chứng.

### 17.2 Baseline

Giống §16.2 về mọi số: bốn database, queue (`notification-alerts_error` = 1), MailHog 0 mail; ổ C 6,977 GB.

### 17.3 Kết quả theo mục

| # | Kiểm tra | Kết quả | Số đo |
|---|---|---|---|
| 1 | Đăng ký → `/login` điền sẵn email → đăng nhập → đăng ký Hà Nội | Đạt | Sync tới read model 3,3 s (lần khác 2,4 s) |
| 2 | Alert → huy hiệu, hai tab | Đạt | Tab A 56,4 s, tab B 56,4 s |
| 2 | Composite → huy hiệu, hai tab | Đạt | 59,8 s cả hai tab |
| 2 | Chỉ một tab gọi `unread-count` (đếm bằng `page.route`) | Đạt | 2 / 0 |
| 2 | Ẩn tab đại diện 75 s | Đạt | Tab ẩn 0, tab còn lại nhận vai trò: 1 |
| 2 | Ẩn cả hai 75 s | Đạt | 0 / 0 |
| 2 | Mail | Đạt | 2 mail (`aqi-unhealthy`, `respiratory-risk`), `sent` 2 |
| 3 | Danh sách, "Load more" | Đạt | 20 → 27 dòng |
| 3 | Đánh dấu một dòng | Đạt | Giao diện và DB 26 chưa đọc |
| 3 | Lọc Unread only | Đạt | 26 dòng, tất cả chưa đọc |
| 3 | Thông báo mới khi đang mở | Đạt (lỗi §17.5 đã sửa) | Nút sau 59,6 s, đúng chữ `1 new notification — Refresh`, trong vùng `aria-live`; danh sách không tự thu; bấm xong focus về `h1` |
| 3 | Read-all | Đạt | `upTo` đúng id mới nhất đang hiển thị; thông báo đến sau vẫn chưa đọc; huy hiệu 1 |
| 3 | So từng dòng UI ↔ `notifications.read_at` | Đạt | 27/27, 27/27, 29/29; 0 lệch |
| 4 | Đăng xuất một tab → tab kia về `/login` | Đạt | Không còn nội dung thông báo |
| 4 | Đổi tài khoản ở tab hai → tab cũ tải lại | Đạt | Không còn tiêu đề, email, tên của người trước; `localStorage` 0 giá trị khớp; không có huy hiệu |
| 5 | IDOR trên giao diện | Đạt | B: 0 thông báo, "No notifications.", không có subscription; `POST /{id A}/read` 404, `read-all` với id A 404, cùng `type` với id không tồn tại; dòng của A vẫn chưa đọc |
| 6 | Ẩn danh: bản đồ, xếp hạng, chi tiết vùng | Đạt | 28 marker, 28 liên kết; canvas 1110 × 280, 20 318 pixel vẽ; "View as table" 1 dòng |
| 6 | Bàn phím | Đạt | Trang bản đồ 96 điểm dừng (28 marker, 28 liên kết, 28 nút Show), 0 lần lặp, thoát khỏi tài liệu ở cuối; trang vùng 0 lần lặp; đổi `Period` bằng phím |
| 7 | Hiệu năng | Chỉ báo số | §17.4 |
| 8 | Rò rỉ log | Đạt | §17.6 |

Về cooldown mail: đợt 25 cảnh báo cùng luật cùng vùng cho `sent` 2, `suppressed` 25 (cuối kịch bản 27): đúng thiết kế, thông báo in-app vẫn tạo đủ.

### 17.4 Hiệu năng (5 lượt, mỗi lượt một context trống, localhost)

| Chỉ số | Nhỏ nhất | Trung vị | Lớn nhất |
|---|---|---|---|
| DOMContentLoaded | 45,5 ms | 48,4 ms | 65,9 ms |
| load | 61,2 ms | 65,8 ms | 86,7 ms |

| JS | Trên đường truyền (gzip) | Giải nén |
|---|---|---|
| Ban đầu (2 file trong `index.html`) | **47.646 byte (47,65 KB)**, giống hệt cả 5 lượt | 130.374 byte |
| Toàn bộ JS khi mở `/` (7 file, gồm bản đồ) | 95.514 byte | 289.747 byte |

Con số 47,68 KB trong yêu cầu lệch 0,03 KB so với số đo ở đây và ở §15.11 (47,65 KB). Số đo trên một máy, localhost, không có độ trễ mạng; `load` không chờ tile.

### 17.5 Lỗi thật (đã sửa, §17.10): nút Refresh không xuất hiện ngay sau khi tải trang

**Bằng chứng** (`c03`, ảnh ở `.tmp/e2e-c-gap/`): tải đầy đủ `/notifications` với 1 thông báo, phát một cảnh báo mới trước lần thăm dò đầu.

| Thời điểm | `unread-count` đã gọi | Huy hiệu | Nút Refresh | Dòng trên danh sách | Dòng trong DB |
|---|---|---|---|---|---|
| Sau lần thăm dò đầu | 1 | **2** | **0** | **1** | 2 |

Danh sách cũ, huy hiệu đúng, không có gì mời làm mới. Lần chạy đầu của `c01` cũng gặp đúng hiện tượng này (huy hiệu 27, chờ 90 s không có nút).

**Cơ chế** (đọc mã): `UnreadTracker.apply` không coi lần biết số đầu tiên là tăng; khi tải đầy đủ trang, tracker về trạng thái chưa biết, còn `ew.unread.lastPollAt` làm lần thăm dò đầu trễ tới 60 s. Thông báo đến trong khoảng đó nằm luôn trong mốc. Điều hướng trong ứng dụng không gặp vì tracker giữ nguyên; khi đã có mốc thì nút xuất hiện đúng (mục 3).

**Mức độ:** chỉ một lần sau mỗi lần tải đầy đủ trang, tối đa 60 s; huy hiệu vẫn đúng; không mất dữ liệu.

**Hướng đã chọn:** (a) hộp thư lấy số chưa đọc cùng lúc với danh sách, tốn thêm một request mỗi lần tải. Không chọn (b) lưu số vào `localStorage` vì số cũ có thể sai khi tab khác đã đọc. Cách sửa và kết quả ở §17.10.

### 17.6 Rò rỉ log (đếm trong container, chỉ in số)

Mẫu: JWT, refresh token, API key đầy đủ, email `@test.invalid`, mật khẩu thử, cursor (`djEu...`), khóa ký, khóa nội bộ. Mỗi mẫu có một dòng đối chứng dương và tăng đúng 1.

| Container | Dòng log | Mọi mẫu | Đối chứng |
|---|---|---|---|
| `frontend` | 595 | 0 | 1 mỗi mẫu (không có khóa) |
| `gateway` (hạn mức nâng, đếm trước khi recreate) | 230 | 0 | 1 mỗi mẫu |
| `identity-api` | 949 | 0 | 1 mỗi mẫu |
| `notification-worker` | 381 | 0 | 1 mỗi mẫu (không có khóa nội bộ) |

`gateway` ở lượt Phần 1 (542 dòng) đếm 0 cho các mẫu còn lại nhưng **không đếm cursor** do lỗi cột trong script đếm đã sửa sau đó; Phần 1 chỉ tải trang đầu nên không dùng cursor.

### 17.7 Điểm trái dự đoán

| # | Nội dung | Loại |
|---|---|---|
| 1 | Nút Refresh không có sau khi tải trang (§17.5) | **Lỗi thật**, đã sửa (§17.10) |
| 2 | SPA không có URL riêng cho từng thông báo: `/notifications/<id của A>` ra trang "Page not found" chung, không phải "not found" theo ngữ cảnh thông báo | Hành vi hiện có; không lộ dữ liệu; "not found" theo ngữ cảnh chỉ có ở API (404 `notification-not-found`) |
| 3 | `fetch('/')` trong spec hiệu năng bị `connect-src` chặn: đúng CSP, lỗi của spec, đã sửa | Lỗi spec |
| 4 | Selector `getByLabel('Region')` trùng vùng `aria-labelledby` | Lỗi spec, đã sửa |
| 5 | Dữ liệu `readings` chỉ một giờ nên biểu đồ thật và bảng chỉ có một mốc | Giới hạn dữ liệu |
| 6 | Bấm "Load more" trong lúc danh sách đang tải lại làm **hủy** lần tải đó: `loadMore` gọi `freshSignal()` hủy `loadFirst`, và nút không bị khóa khi `loading`. Danh sách cũ ở lại, trang sau được nối vào. Chrome gặp ở `c01` sau read-all: 28 dòng = 20 dòng cũ (19 chưa đọc) + 8 dòng trang sau, DB 29 dòng, 1 chưa đọc | **Lỗi thật nhỏ, có từ trước, đã sửa** (§17.11); tái hiện tất định bằng test đỏ |

### 17.8 Dọn và trạng thái cuối

Số dòng in trước khi xóa, điều kiện là `@test.invalid` hoặc `user_id` của các tài khoản đó; 0 tài khoản thử còn vai trò admin:

| Bảng | Xóa |
|---|---|
| `identity_db.users` (cascade `subscriptions` 5, `refresh_tokens` 17) | 14 |
| `notification_db.notification_deliveries` / `notifications` | 240 / 240 |
| `notification_db.subscriptions` (không chạm seed) / `subscription_sync_state` | 5 / 14 |
| MailHog (theo ID, mọi người nhận `test.invalid`) | 10 |

Sau dọn, `diff` giữa baseline và hiện trạng (bốn database, seed, `readings` mới nhất, queue, MailHog): **không khác**. Gateway đã recreate về hạn mức mặc định (`Account=120`) rồi dừng. Trạng thái cuối: chỉ `postgres` và `frontend` chạy. Ổ C 6,977 GB trước, 6,975 GB sau.

### 17.9 Còn [chưa kiểm]

- 3c chỉ chạy trên Edge (B12, B10 ở §16.11 chạy cả Chrome).
- Giao diện chỉ hiện đã đọc / chưa đọc, nên so với DB là so trạng thái, không so giá trị thời điểm `read_at`.
- Tab bị ẩn thật: `setHidden` chỉ mô phỏng.
- Hiệu năng qua mạng thật, thiết bị yếu.
- Khoảng trống trong dữ liệu thật của biểu đồ.
- Trình duyệt có giao diện, Firefox, Safari.

### 17.10 Sửa lỗi nút Refresh (2026-11-09)

**Quyết định:** hướng (a). Mỗi lần hộp thư tải (`loadFirst`: lần đầu, Refresh, đổi bộ lọc, sau read-all) lấy danh sách và `unread-count` **song song**, dùng số đó làm mốc. Không dùng `localStorage` làm nguồn số mốc.

**Thay đổi** (`8708093`): `useInbox.loadFirst` dùng `Promise.all`; `UnreadPoller.applyBaseline(count)` ghi vào tracker (nguồn `'baseline'`) rồi phát qua `BroadcastChannel`, nên huy hiệu chung và tab khác cập nhật ngay. Lần thăm dò đầu so với mốc. Mốc giảm khi tab này hoặc tab khác đánh dấu đã đọc, giữ nguyên đường cũ. Không lấy được số thì danh sách vẫn hiện và lần thăm dò đầu làm mốc như trước.

**Test:** viết đỏ trước (22 test đỏ), sửa xong 789 test xanh (trước đó 766, thêm 23). Ca: đúng kịch bản lỗi, đồng hồ giả; lấy song song; trả lời theo hai thứ tự; thông báo đến đúng lúc hai yêu cầu trả về (hai chiều); lần tải bị thay thế; `unread-count` lỗi; mốc sau Refresh; mốc sau read-all; đánh dấu đã đọc; huy hiệu; phát qua kênh; hai tab. Các test cũ ngầm giả định "chưa có mốc khi mở" đã đổi sang server trả số thật.

**Thử đột biến:** 13/13 đỏ, SHA-256 của 2 file khôi phục khớp: bỏ lấy song song, không làm mốc, không làm mốc lại sau Refresh, không cập nhật huy hiệu, không giảm mốc khi đọc, đếm sai N (2 biến thể), không phát kênh, lỗi đếm làm hỏng danh sách, không xóa nút, áp dụng số của lần tải đã bị thay, mốc tính là tăng, chỉ lấy số khi chưa biết.

**Kết quả với stack thật** (image frontend build lại, hạn mức Gateway nâng qua biến shell):

| Spec | Edge | Chrome |
|---|---|---|
| `c03`: `unread-count` 1 → 2; huy hiệu 2; nút **1**; danh sách 1 dòng; DB 2 dòng | **Đạt** | **Đạt** |
| `c01`: thông báo đến ngay sau khi tải, không chờ lần thăm dò đầu; nút sau | **Đạt**, 55,5 s | **Đạt**, 55,6 s |
| `c01`: huy hiệu hai tab (alert / composite) | 55,2 / 59,9 s | 54,8 / 60,0 s |
| `c01`: so từng dòng UI ↔ DB | 27/27, 27/27, 29/29; 0 lệch | giống |
| `c04` (2 test) | Đạt | Đạt |

Chrome trượt `c01` ở lần chạy đầu sau khi sửa, tại bước read-all (28 dòng, 19 chưa đọc so với DB 29 và 1). Nguyên nhân xem dòng 6 của §17.7; đã sửa điều kiện chờ trong spec, chạy lại cả hai trình duyệt đều đạt.

**Giới hạn còn lại của cách sửa** (có test `known limit`): thông báo đến giữa hai lần đọc DB của hai yêu cầu song song, được đếm nhưng chưa nằm trong danh sách, sẽ không có nút; huy hiệu vẫn đúng. Khoảng hở chỉ còn bằng chênh lệch giữa hai lần đọc. Chiều ngược lại (đã có trong danh sách, chưa được đếm) cho một nút thừa, vô hại.

**Rò rỉ log** (đếm trong container, đối chứng dương tăng đúng 1 mỗi mẫu, gồm cursor): `frontend` 423 dòng, `gateway` 394, `identity-api` 1022, `notification-worker` 538; mọi mẫu 0.

**Dọn:** xóa có điều kiện `users` 14 (cascade `subscriptions` 10, `refresh_tokens` 20), `notifications` / `notification_deliveries` 763 / 763, `notification_db.subscriptions` 10, `subscription_sync_state` 14, MailHog 20 mail theo ID. `diff` với baseline: **không khác**, `notification-alerts_error` vẫn 1. Gateway về mặc định rồi dừng; chỉ còn `postgres` và `frontend`. Ổ C 6,984 GB trước, 6,979 GB sau.

### 17.11 Sửa lỗi "Load more" hủy lần tải lại (2026-11-09)

**Cơ chế** (dòng 6 của §17.7): `loadMore` gọi `freshSignal()` nên hủy `loadFirst` đang chạy; khối `finally` của `loadFirst` bỏ qua khi đã hủy nên `loading` còn kẹt ở `true`.

**Thay đổi** (`5bf8127`): nút "Load more" có `disabled` và `aria-busy` theo `loading || loadingMore`; `loadMore` tự bỏ qua khi `loading`, để cú bấm đã nằm trong hàng đợi cũng không hủy được lần tải. Lần tải đang chạy không bao giờ bị bỏ. Chặn 429 vẫn khóa nút nhưng không báo `aria-busy`.

**Test:** viết đỏ trước (10 test đỏ, đúng lý do), sửa xong 799 test xanh (trước đó 789), typecheck sạch. Ca: bình thường; khóa và mở khi tải lại do bộ lọc / do read-all; bấm trong lúc tải lại không hủy (hai nguyên nhân); gọi thẳng `loadMore` lúc đang tải; mở khóa sau lỗi 502 và vẫn tải được trang sau; hai lần tải lại chồng nhau; khóa khi đang tải trang của chính nó; 429.

**Thử đột biến:** 13/13 đỏ, SHA-256 của 2 file khôi phục khớp: bỏ khóa ở nút, bỏ khóa trong `loadMore`, bỏ cả hai lớp, khóa sai điều kiện (4 biến thể: `&&`, chỉ `loading`, chỉ `loadingMore`, phủ định), bỏ khóa khi 429, không mở khóa sau lỗi, bỏ `aria-busy`, `aria-busy` tính cả 429, cố định `true`, chỉ theo `loadingMore`.

**Kết quả với stack thật** (image frontend build lại, hạn mức Gateway nâng qua biến shell):

| Spec | Edge | Chrome |
|---|---|---|
| `c01` | **Đạt**, 333,8 s | **Đạt**, 332,6 s |
| `c01`: so từng dòng UI ↔ DB (ban đầu / sau đánh dấu một / sau read-all) | 27/27, 27/27, 29/29; 0 lệch | giống |
| `c01`: chưa đọc sau read-all, UI / DB | 1 / 1 | 1 / 1 (lần trước 19 / 1) |
| `c01`: huy hiệu hai tab (alert / composite) | 56,1 / 59,9 s | 55,4 / 60,0 s |
| `c03`: `unread-count` 1 → 2; huy hiệu 2; nút 1; danh sách 1 dòng; DB 2 dòng | **Đạt**, 65,9 s | **Đạt**, 63,6 s |

**Rò rỉ log** (đếm trong container, trước khi tạo lại, đối chứng dương tăng đúng 1 mỗi mẫu, gồm cursor): `frontend` 172 dòng, `gateway` 147, `identity-api` 1052, `notification-worker` 621; mọi mẫu 0.

**Dọn:** xóa có điều kiện `users` 4 (kèm `subscriptions` 4, `refresh_tokens` 6, không tài khoản thử nào là admin), `notifications` / `notification_deliveries` 128 / 128, `notification_db.subscriptions` 4, `subscription_sync_state` 4, MailHog 7 mail theo ID. `diff` với baseline: **không khác**, `notification-alerts_error` vẫn 1. Gateway về mặc định (`Account=120`) rồi dừng; chỉ còn `postgres` và `frontend`. Ổ C 7,588 GB trước build, 7,588 GB sau build, 7,453 GB lúc kết thúc.

**Ghi nhận, chưa xử lý (về sau đã sửa phần bootstrap DB, `docs/system-test-plan.md` §5.11):** `gateway` thoát mã **139** ở lần dừng ngay sau khi tạo lại để trả hạn mức về mặc định; ba service còn lại mã 0. Nguyên nhân thấy trong log: SIGTERM đến 1,2 s sau khi khởi động, đúng lúc Kestrel đang bind cổng, `TaskCanceledException` lọt ra `app.Run()`. Không phải lỗi khi đang chạy. Đã đưa vào `docs/system-test-plan.md` (R11).

### 17.12 Lỗi tải còn sót sau khi tải lại thành công (2026-11-09)

**Lỗi** (phát hiện ở d3 của kiểm toàn hệ thống, `docs/system-test-plan.md` §5.14): Gateway tắt, hộp thư báo `Could not reach the server…`; Gateway về, danh sách tải lại được, nhưng thông báo lỗi vẫn nằm trên trang.

**Nguyên nhân:** `useFeedback.report` chỉ thay thông báo khi có lỗi mới, không ai gọi `clear()` khi tải thành công.

**Quy tắc đã chốt:** lỗi được gắn với nguồn. `report(error, source)` ghi nguồn, `resolve(source)` chỉ xóa lỗi của đúng nguồn đó và chỉ khi lần tải **đã có kết quả thành công**. Lỗi không mang nguồn (thao tác: đánh dấu đã đọc, read-all, đổi vai trò) không bị lần tải nào xóa. Thông báo 429 không bị `resolve` đụng tới. Lỗi mới thay thẳng lỗi cũ, nên không nhấp nháy.

**Rà soát mọi view:**

| View | Mẫu lỗi sót? | Lý do / xử lý |
|---|---|---|
| `NotificationsView` | **Có** | Nguồn `inbox-list` cho trang đầu và "Load more" (`30b9a7c`) |
| `AdminUsersView` | **Có** | `loadError` chỉ báo khi khác null, lỗi cũ ở lại khi đổi bộ lọc thành công. Nguồn `admin-users-list` (`8d67ae8`) |
| `SubscriptionsView` | Không | Tải một lần lúc mở trang; mọi lần tải lại nằm trong `save` / `remove`, vốn `clearMessages()` trước |
| `AccountView` | Không | Tải một lần lúc mở trang; `saveName` và `changePassword` đều `clear()` trước |
| `ApiKeysSection` | Không | Tải lúc mở trang; `create` và `revoke` đều `clear()` trước |
| `LoginView`, `RegisterView` | Không | Không dùng `useFeedback`, không có lần tải; `formError` đặt lại đầu mỗi lần gửi |
| `MapView` | Không | Không dùng `useFeedback`; `usePolledResource` đặt `error = null` khi tải thành công |
| `RegionView` | Không | `pageError` như trên; `trendError` từ `useLatestRequest` đặt null khi bắt đầu lần chạy mới (không sót, chỉ biến mất sớm hơn; giữ nguyên) |

**Test:** viết đỏ trước (16 test đỏ), sửa xong 822 test xanh (trước đó 799, thêm 23). Ca: tải lại thành công; "Load more" lỗi rồi thành công; lỗi còn nguyên trong lúc đang tải (không nhấp nháy); lỗi mới thay lỗi cũ; lần tải bị thay thế không xóa lỗi; lỗi đánh dấu đã đọc / read-all còn khi danh sách tải lại và khi `unread-count` thành công; 429 giữ nguyên.

**Thử đột biến:** 18 đột biến, 17 đỏ, SHA-256 của 4 file khôi phục khớp. M18 (`clear` không đặt lại nguồn) sống và là tương đương: nguồn chỉ có nghĩa khi đang có lỗi, và mỗi lần gán lỗi đều gán lại nguồn.

Kết quả với stack thật ở `docs/system-test-plan.md`.
