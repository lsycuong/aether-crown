# Playbook Gửi Prompt Viết & Bảo Trì Tài Liệu `docs/handbook/`

> Chọn **1 trong 3 cách dùng** bên dưới tùy nhu cầu của bạn.

---

## Cách A — Khuyên dùng nhất: 9 Prompt Theo Miền (Sạch Ngữ Cảnh, Không Đè Nhau)
Mở 9 session (hoặc gộp 2 miền nhỏ vào 1 chat sạch, tối đa 1 domain/file mỗi lượt) rồi gửi prompt tương ứng dưới đây. Nếu dùng lại các session cũ `Phase 01..17` đã từng làm đúng phần đó cũng được — **chỉ cần giữ nguyên tắc mỗi miền nối tiếp đúng file `01..09` của mình và BẮT BUỘC đọc lại code thật trên đĩa**:

### Khuôn Prompt gửi cho từng miền (`01` .. `09`)
*(Thay `<DOC_FILE>` và `<PHAM_VI>` theo bảng ở `00_INDEX_AND_INVARIANTS.md`)*
```text
Đọc E:\Download\ReferenceArchive\AetherCrown\docs\handbook\00_INDEX_AND_INVARIANTS.md và mở toàn bộ code THỰC TẾ ĐANG CÓ TRÊN ĐĨA thuộc phạm vi của E:\Download\ReferenceArchive\AetherCrown\docs\handbook\<DOC_FILE>.

Nhiệm vụ của bạn là đọc kỹ toàn bộ code hiện tại trong danh sách file của <DOC_FILE> (nếu thấy file liên đới cần hiểu rõ luồng chạy thì tự do đọc thêm, không bị bó chân), đồng thời đối chiếu nhanh với mã gốc ở E:\Download\ReferenceArchive\ReferenceArchive\ (chỉ đọc) nếu có phần kế thừa/parity quan trọng, rồi VIẾT ĐẦY ĐỦ & CHÍNH XÁC nội dung cho <DOC_FILE>:
1. Tổng quan vai trò & Luồng chạy end-to-end (kèm sơ đồ dữ liệu / thứ tự gọi hàm thật).
2. Bản đồ File -> Lớp / Hàm trọng tâm (ghi đúng tên file, tên hàm đang tồn tại trên đĩa — cấm đoán mò theo trí nhớ cũ).
3. Cơ chế hoạt động chi tiết (công thức, cấu trúc dữ liệu SoA/pool/state machine, thông số cân bằng/ngưỡng quan trọng).
4. Hợp đồng Hiệu năng & Các bẫy đã gặp (zero-alloc, GPU batching/upload, GC, thread, gotchas khi sửa).
5. Công thức Sửa/Thêm Nhanh (How-To Recipes từng bước cho agent sau muốn thêm/chỉnh tính năng trong miền này).
6. Đối chiếu nhanh với bản gốc Aether Crown (những class Java / file gốc tương ứng và điểm khác biệt kiến trúc nếu có).

Nếu phát hiện nội dung trước đó trong <DOC_FILE> viết thiếu hoặc sai so với code thật, sửa đắp bù cho chuẩn 100%. Giữ tài liệu rõ ràng, chính xác, súc tích (khoảng 250–500 dòng). Không sửa code C#, chỉ viết tài liệu.
```

---

## Cách B — Nếu bạn muốn gửi tuần tự qua 17 Session `Phase 00..17` cũ
Khi gửi vào 1 session cũ đang mở ở `Phase XX`:
```text
Đọc E:\Download\ReferenceArchive\AetherCrown\docs\handbook\00_INDEX_AND_INVARIANTS.md để biết cấu trúc thư mục tài liệu chung.
Xác định các file thuộc phần bạn vừa phụ trách ở Phase này (bạn được tự do đọc bất kỳ file .cs / .gdshader / thư mục game gốc nào liên quan để nắm đủ luồng chạy).
LƯU Ý QUAN TRỌNG: Không viết dựa trên trí nhớ cũ — hãy đọc trực tiếp code C# THỰC TẾ ĐANG NẰM TRÊN ĐĨA lúc này (vì các phase sau hoặc Phase 17 có thể đã refactor/tối ưu lại).
Mở các file chuyên đề tương ứng trong E:\Download\ReferenceArchive\AetherCrown\docs\handbook\01..09_*.md:
- Nếu file còn trống khung, viết đầy đủ từ code thật.
- Nếu session trước đã viết vào file đó rồi, hãy RÀ SOÁT ĐỐI CHIẾU VỚI CODE THẬT: giữ lại phần đúng, BỔ SUNG những cơ chế/hàm/bẫy hiệu năng bị thiếu, và SỬA LẠI ngay những chỗ tài liệu viết lệch so với code hiện tại.
Đặc biệt ghi rõ phần "Cơ chế hoạt động", "Công thức How-To khi sửa/thêm mới", "Lưu ý tối ưu hiệu năng RTS (0-alloc/batching/frame-time)", và "File gốc tương ứng trong E:\Download\ReferenceArchive\ReferenceArchive\" để agent sau chỉ cần đọc tài liệu này là làm ngay không cần mò từ đầu. Không sửa code nguồn C#.
```

---

## Bước Chốt Cuối (Bắt buộc sau khi các session viết xong `01..09` — Mở 1 Session Mới Sạch)
Sau khi mọi miền đã viết xong, mở **1 session chat mới sạch** và gửi prompt rà soát tổng thể này:
```text
Hãy làm Total Documentation Auditor cho E:\Download\ReferenceArchive\AetherCrown\docs\handbook\:
1. Chạy liệt kê toàn bộ file .cs và .gdshader thực tế trong src/ và shaders/, kiểm tra đối chiếu xem có file/tính năng nào bị SÓT chưa xuất hiện trong 01..09_*.md không — nếu sót hoặc lệch đường dẫn/tên hàm so với code thật trên đĩa thì đọc code file đó và bổ sung chuẩn xác ngay.
2. Kiểm tra lại toàn bộ 00_INDEX_AND_INVARIANTS.md xem bảng "Muốn làm X -> Đọc Y -> Mở Z" đã trỏ đúng 100% tới vị trí thực tế chưa.
3. Kiểm tra không có file handbook nào quá dài/lan man (> 550 dòng) hoặc mâu thuẫn giữa hai tài liệu (ví dụ SimCore vs Rendering vs SaveLoad).
Không sửa code C#, chỉ hoàn thiện sạch bộ docs/handbook/.
```

---

## Cách C — Prompt Chuẩn Gửi Cho Agent Mới Khi Bảo Trì / Nâng Cấp Sau Này
Mỗi lần bạn muốn sửa/thêm bất kỳ thứ gì trong tương lai, mở chat mới và dán kèm yêu cầu của bạn:
```text
Trước khi chạm vào code, đọc E:\Download\ReferenceArchive\AetherCrown\docs\handbook\00_INDEX_AND_INVARIANTS.md để tra đúng tài liệu chuyên đề và file C# liên quan (không đọc toàn bộ dự án gây loãng).
- Nếu tính năng cần đối chiếu bản gốc để giữ chất lượng/logic RTS chuẩn: đọc trực tiếp phần tương ứng trong E:\Download\ReferenceArchive\ReferenceArchive\ (CHỈ ĐỌC).
- Mọi thay đổi bắt buộc đặt hiệu năng & độ mượt RTS lên hàng đầu (0-alloc trong hot path, giữ <= 500 dòng/file, pass AetherCrown.Tests & bản Release .exe).
- LIVING DOC RULE: Sau khi sửa xong (hoặc phát hiện logic có sẵn trong code nhưng tài liệu chưa ghi), BẮT BUỘC cập nhật bổ sung vào đúng file trong docs/handbook/ cho khớp 100% với code mới trước khi trả lời.
Yêu cầu hôm nay: [ĐIỀN YÊU CẦU CỦA BẠN VÀO ĐÂY]
```
