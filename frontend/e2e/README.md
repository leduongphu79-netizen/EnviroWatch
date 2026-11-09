# E2E trình duyệt thật (B1–B15, `docs/frontend-design.md` §8.3)

Đã chạy thật ở Bước 3b trên Edge và Chrome, kết quả ở `docs/frontend-design.md` §16. `b12-csp` đạt sau khi thêm `data:` vào `img-src` (§16.11). Spec `c*` là kịch bản Bước 3c (§17), chỉ chạy trên Edge; `c03-new-before-first-poll` hiện **đỏ có chủ đích** (lỗi thật §17.5, chờ quyết định).

## Điều kiện

- Stack chạy qua compose, gồm `frontend` ở `http://localhost:5173` và `gateway` ở `http://localhost:5000`. B12 cần đúng container nginx (Vite dev không đặt CSP).
- Dùng Edge có sẵn (`channel: 'msedge'`). `E2E_CHANNEL=chrome` để đo lại B15 trên Chrome. **Không** `playwright install`.
- Mọi tài khoản do spec tự tạo, email dạng `e2e-<tên>-<thời điểm>@test.invalid`. Mật khẩu là chuỗi dùng một lần trong `support.ts`, không phải bí mật.

```bash
cd frontend
export npm_config_cache=../.tmp/npm-cache
npx playwright test --list      # chỉ liệt kê
npx playwright test e2e/b01-cors-post.spec.ts
```

## Spec cần cấu hình riêng

| Spec | Cấu hình | Lý do |
|---|---|---|
| B7 | Identity tạm `Jwt__AccessTokenLifetime=00:01:30` (cách ở `CLAUDE.md`, mục "Quy trình kiểm container"), và `E2E_SHORT_TOKEN=1` | Đợi token hết hạn thật |
| B10 | Hạn mức mặc định; chạy riêng, sau đó đợi 60 s | `auth-strict` 20 / phút cho cả máy |
| B15 | `GATEWAY_RATE_ACCOUNT=6000` đặt trong shell của lệnh `docker compose up`, không sửa `.env` | 300 yêu cầu vượt 120 / phút |
| Các spec còn lại | Chạy cách nhau hoặc nâng `GATEWAY_RATE_AUTH_STRICT` | Mỗi spec đăng ký / đăng nhập, cùng hạn mức 20 / phút |

## Dọn dữ liệu sau khi chạy

Trước khi chạy, ghi số dòng của bốn database làm baseline. Sau khi chạy, dọn đúng các tài khoản `e2e-%@test.invalid`, in số dòng trước khi xóa, không `TRUNCATE`:

1. `identity_db`: lấy danh sách id bằng `SELECT id FROM users WHERE email LIKE 'e2e-%@test.invalid'`.
2. `notification_db`, với các id đó, theo thứ tự: `DELETE FROM notifications WHERE user_id = ANY(...)`, `DELETE FROM subscriptions WHERE user_id = ANY(...)` (kể cả dòng đã về hưu có email rỗng), `DELETE FROM subscription_sync_state WHERE user_id = ANY(...)`.
3. `identity_db`: `DELETE FROM users WHERE email LIKE 'e2e-%@test.invalid'` (subscriptions, refresh_tokens, api_keys xóa theo FK).
4. `login_throttle` khóa bằng SHA-256 của email nên không lọc được theo tên: tự hết sau 1 giờ, hoặc chỉ xóa khi baseline của bảng này là 0.

So lại với baseline. MailHog chỉ giữ mail trong bộ nhớ.
