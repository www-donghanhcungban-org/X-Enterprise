# Nhà cung cấp AI trong X-Enterprise

Mở **Cài đặt → Trò chuyện**, chọn dịch vụ, kiểm tra đích, nhập khóa Bearer và ID model rồi bấm **Áp dụng**. Để trống ID để thử GET `/models`, sau đó chọn model bằng Ctrl+M. Nhập ID trực tiếp sẽ bỏ qua bước tải danh sách. Chỉ khi gửi hoặc tạo lại câu trả lời ứng dụng mới POST nội dung hội thoại đến `/chat/completions`. Dùng model hỗ trợ chat văn bản và streaming. Phí, nơi xử lý, lưu dữ liệu và khả năng dùng từng model tùy tài khoản, kể cả khi đi qua cổng trung gian.

Mỗi lần mở ứng dụng đều dùng LM Studio. Bấm **Lưu khóa** để mã hóa ngay trên máy mà không gửi yêu cầu hoặc đổi dịch vụ. Nếu thay khóa cho kết nối đang dùng khóa đã lưu, yêu cầu tiếp theo sẽ dùng khóa mới. Với kết nối trước đó không dùng khóa, bấm **Áp dụng** để chuyển sang dùng khóa. Ô nhập được xóa sau mỗi lần thử lưu.

Nếu nhập khóa rồi bấm thẳng **Áp dụng**, khóa cũng được [Windows DPAPI](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata) mã hóa theo tài khoản hiện tại và địa chỉ API trước khi ghi vào `api-keys` trong thư mục dữ liệu, kể cả nếu tải danh sách thất bại. Lần sau để trống ô khóa để dùng lại, nhập khóa mới để thay hoặc chọn **Xóa khóa** để gỡ trên máy. Tiến trình chạy dưới cùng tài khoản Windows có thể giải mã. Xóa tại máy không thu hồi khóa ở nhà cung cấp. Lịch sử trên đĩa theo tùy chọn lưu hiện có, tách theo địa chỉ API, dùng chung giữa các khóa cùng địa chỉ. Không nhập bí mật trong URL. Để xem lại hội thoại, áp dụng lại đúng địa chỉ. Chỉ dẫn chung, LM_API_TOKEN, công cụ CAD và Studio vẫn dành cho luồng cục bộ.

Tên dịch vụ ở thanh bên cho biết cấu hình đã chọn. Mỗi phản hồi API, kể cả danh sách model hoặc toàn bộ luồng trả lời, được giới hạn ở 16 MiB. Khi dữ liệu bị hỏng, bị ngắt, bị lọc hoặc model yêu cầu công cụ, hãy kiểm tra cảnh báo trước khi dùng câu trả lời. Nếu đang tạo lại và nhận được một phần câu mới, bấm **Hoàn tác** để lấy lại câu cũ.

## Địa chỉ riêng

Chọn **API tùy chỉnh** và thay phần trong ngoặc bằng giá trị do dịch vụ cấp. Ví dụ với kết nối hỗ trợ Bearer và Chat Completions

- [Azure OpenAI](https://learn.microsoft.com/en-us/azure/ai-foundry/openai/api-version-lifecycle) dùng `https://{resource}.openai.azure.com/openai/v1` với tên deployment.
- [Cloudflare Workers AI](https://developers.cloudflare.com/workers-ai/configuration/open-ai-compatibility/) dùng `https://api.cloudflare.com/client/v4/accounts/{account_id}/ai/v1`.
- [Alibaba Model Studio](https://www.alibabacloud.com/help/en/model-studio/compatibility-of-openai-with-dashscope) dùng `https://{WorkspaceId}.ap-southeast-1.maas.aliyuncs.com/compatible-mode/v1` cho Singapore.
- [Amazon Bedrock](https://docs.aws.amazon.com/bedrock/latest/userguide/inference-chat-completions.html) dùng `https://bedrock-runtime.{region}.amazonaws.com/openai/v1` với API key tại vùng hỗ trợ.

## Danh mục tích hợp

Đối chiếu ngày 27/12/2026, chưa thử khóa thật. Baidu, BytePlus, STACKIT và Volcengine dựa trên trích đoạn tài liệu chính thức. Grok đã đánh dấu giao diện này là cũ. Bảng được nhúng khi biên dịch, thay URL là thay đích nhận dữ liệu và khóa.

| Dịch vụ | URL gốc | Nguồn |
| --- | --- | --- |
| AI/ML API | https://api.aimlapi.com/v1 | [API](https://docs.aimlapi.com/api-references/text-models-llm) |
| Anthropic Claude | https://api.anthropic.com/v1 | [API](https://platform.claude.com/docs/en/api/openai-sdk) |
| Baidu Qianfan | https://qianfan.baidubce.com/v2 | [API](https://cloud.baidu.com/doc/qianfan-api/s/wmwbl48n4?tab=guide) |
| BytePlus ModelArk | https://ark.ap-southeast.bytepluses.com/api/v3 | [API](https://docs.byteplus.com/en/docs/ModelArk/base-url-and-authentication) |
| Cerebras | https://api.cerebras.ai/v1 | [API](https://inference-docs.cerebras.ai/api-reference/authentication) |
| Cohere | https://api.cohere.ai/compatibility/v1 | [API](https://docs.cohere.com/docs/compatibility-api) |
| DeepInfra | https://api.deepinfra.com/v1/openai | [API](https://docs.deepinfra.com/quickstart) |
| DeepSeek | https://api.deepseek.com | [API](https://api-docs.deepseek.com/) |
| Fireworks AI | https://api.fireworks.ai/inference/v1 | [API](https://docs.fireworks.ai/getting-started/quickstart) |
| Google Gemini | https://generativelanguage.googleapis.com/v1beta/openai | [API](https://ai.google.dev/gemini-api/docs/openai) |
| Groq | https://api.groq.com/openai/v1 | [API](https://console.groq.com/docs/api-reference) |
| Hugging Face | https://router.huggingface.co/v1 | [API](https://huggingface.co/docs/inference-providers/index) |
| IONOS | https://openai.inference.de-txl.ionos.com/v1 | [API](https://docs.ionos.com/cloud/ai/ai-model-hub/how-tos/text-generation) |
| Maritaca AI | https://chat.maritaca.ai/api | [API](https://docs.maritaca.ai/en/s5-quick-start) |
| MiniMax | https://api.minimax.io/v1 | [API](https://platform.minimax.io/docs/guides/text-generation) |
| Mistral | https://api.mistral.ai/openai/v1 | [API](https://docs.mistral.ai/inference/conversations/chat-completion) |
| Moonshot Kimi | https://api.moonshot.ai/v1 | [API](https://platform.kimi.ai/docs/get-your-api-key) |
| NAVER CLOVA Studio | https://clovastudio.stream.ntruss.com/v1/openai | [API](https://api.ncloud-docs.com/docs/en/clovastudio-openaicompatibility) |
| Nebius Token Factory | https://api.tokenfactory.nebius.com/v1 | [API](https://docs.tokenfactory.nebius.com/quickstart) |
| NVIDIA | https://integrate.api.nvidia.com/v1 | [API](https://docs.api.nvidia.com/nim/reference/mistralai-mixtral-8x7b-instruct-infer) |
| Ollama | http://127.0.0.1:11434/v1 | [API](https://docs.ollama.com/openai) |
| OpenAI | https://api.openai.com/v1 | [API](https://platform.openai.com/docs/api-reference/chat/create) |
| OpenRouter | https://openrouter.ai/api/v1 | [API](https://learn.openrouter.ai/courses/first-request/make-a-request) |
| Sakura AI Engine | https://api.ai.sakura.ad.jp/v1 | [API](https://manual.sakura.ad.jp/api/cloud/portal/ai-engine-inference-api/index.html) |
| SambaNova | https://api.sambanova.ai/v1 | [API](https://docs.sambanova.ai/docs/api-reference/chat-completions/create-chat-based-completion) |
| Sarvam | https://api.sarvam.ai/v1 | [API](https://docs.sarvam.ai/api-reference/chat/chat-completions-v1) |
| Scaleway | https://api.scaleway.ai/v1 | [API](https://www.scaleway.com/en/docs/generative-apis/api-cli/using-chat-api/) |
| SEA-LION | https://api.sea-lion.ai/v1 | [API](https://docs.sea-lion.ai/guides/inferencing/api) |
| SiliconFlow | https://api.siliconflow.com/v1 | [API](https://docs.siliconflow.com/en/api-reference/chat-completions/chat-completions) |
| STACKIT | https://api.openai-compat.model-serving.eu01.onstackit.cloud/v1 | [API](https://docs.stackit.cloud/products/data-and-ai/ai-model-serving/getting-started/getting-started-with-shared-models/) |
| Tencent TokenHub | https://tokenhub.tencentmaas.com/v1 | [API](https://cloud.tencent.com/document/product/1729/111007) |
| Together AI | https://api.together.ai/v1 | [API](https://docs.together.ai/docs/quickstart) |
| Upstage | https://api.upstage.ai/v1 | [API](https://console.upstage.ai/api/chat) |
| Vercel AI Gateway | https://ai-gateway.vercel.sh/v1 | [API](https://vercel.com/docs/ai-gateway/getting-started) |
| Volcengine Ark | https://ark.cn-beijing.volces.com/api/v3 | [API](https://docs.volcengine.com/docs/ark/base-url-and-authentication?lang=en) |
| xAI Grok (legacy) | https://api.grok.com/v1 | [API](https://docs.grok.com/developers/model-capabilities/legacy/chat-completions) |
| Z.ai | https://api.z.ai/api/paas/v4 | [API](https://docs.z.ai/guides/overview/quick-start) |
