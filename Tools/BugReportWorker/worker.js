// EmpireCraft 错误上报(Cloudflare Worker "empirecraft-bug-report"，workers.dev)。
// 2026-12-08 从 Cloudflare 后台取下现行代码入库备查(以前只在后台)，除收件地址外原样；这次没改、没重新部署。
// 绑定：R2 桶 BUG_REPORTS = empirecraft-bug-reports，密钥 RESEND_API_KEY。
// 国内连不上 workers.dev：国内线路是阿里云大厅进程里的 Tools/TerminalLobby/bug_report_service.py(bug.cmhai.tech，接口相同)。
// 已知：只收 Player.log / EmpireCraft-report.txt / EmpireCraft.debug.log 三种、合计 20 MB，附带存档(EmpireCraftModData.json)的报告
// 在这条线上存不全、游戏端判失败后改交国内线路。
export default {
  async fetch(request, env) {
    if (request.method !== "POST") {
      return json(
        {
          success: false,
          error: "Method Not Allowed"
        },
        405
      );
    }

    try {
      const contentType =
        request.headers.get("Content-Type") || "";

      if (
        !contentType
          .toLowerCase()
          .startsWith("multipart/form-data")
      ) {
        return json(
          {
            success: false,
            error: "Expected multipart/form-data"
          },
          400
        );
      }

      const formData = await request.formData();

      const reportId = crypto.randomUUID();

      const now = new Date();

      const date =
        now.getUTCFullYear() +
        "-" +
        String(now.getUTCMonth() + 1).padStart(2, "0") +
        "-" +
        String(now.getUTCDate()).padStart(2, "0");

      const empirecraftVersion =
        request.headers.get("X-EmpireCraft-Version") ||
        String(
          formData.get("empirecraftVersion") ||
          "unknown"
        );

      const worldboxVersion =
        request.headers.get("X-WorldBox-Version") ||
        String(
          formData.get("worldboxVersion") ||
          "unknown"
        );

      const reportTime =
        request.headers.get(
          "X-EmpireCraft-Report-Time"
        ) || "unknown";

      const allowedNames = new Set([
        "Player.log",
        "EmpireCraft-report.txt",
        "EmpireCraft.debug.log"
      ]);

      const files = formData.getAll("files");

      let savedFiles = 0;
      let combinedBytes = 0;

      const maximumCombinedBytes =
        20 * 1024 * 1024;

      const emailAttachments = [];

      for (const entry of files) {
        if (
          !entry ||
          typeof entry === "string" ||
          typeof entry.arrayBuffer !== "function"
        ) {
          continue;
        }

        const originalName =
          entry.name || "file";

        if (!allowedNames.has(originalName)) {
          continue;
        }

        const bytes =
          await entry.arrayBuffer();

        combinedBytes += bytes.byteLength;

        if (
          combinedBytes >
          maximumCombinedBytes
        ) {
          return json(
            {
              success: false,
              error: "Report too large"
            },
            413
          );
        }

        // -------------------------
        // Save to Cloudflare R2
        // -------------------------

        const key =
          `reports/${date}/${reportId}/${originalName}`;

        await env.BUG_REPORTS.put(
          key,
          bytes,
          {
            httpMetadata: {
              contentType:
                entry.type ||
                "application/octet-stream"
            },

            customMetadata: {
              reportId,
              empirecraftVersion,
              worldboxVersion,
              reportTime
            }
          }
        );

        savedFiles++;

        // -------------------------
        // Prepare email attachment
        // -------------------------

        emailAttachments.push({
          filename: originalName,
          content: arrayBufferToBase64(bytes)
        });
      }

      if (savedFiles === 0) {
        return json(
          {
            success: false,
            error:
              "No supported report files received"
          },
          400
        );
      }

      // -------------------------
      // Save manifest to R2
      // -------------------------

      const manifest = {
        success: true,
        reportId,
        receivedAt:
          new Date().toISOString(),
        empirecraftVersion,
        worldboxVersion,
        reportTime,
        savedFiles
      };

      const manifestKey =
        `reports/${date}/${reportId}/manifest.json`;

      await env.BUG_REPORTS.put(
        manifestKey,
        JSON.stringify(
          manifest,
          null,
          2
        ),
        {
          httpMetadata: {
            contentType:
              "application/json"
          }
        }
      );

      // -------------------------
      // Send email with Resend
      // -------------------------

      let emailSent = false;
      let emailError = null;

      try {
        const emailResponse =
          await fetch(
            "https://api.resend.com/emails",
            {
              method: "POST",

              headers: {
                "Authorization":
                  `Bearer ${env.RESEND_API_KEY}`,

                "Content-Type":
                  "application/json"
              },

              body: JSON.stringify({
                from:
                  "EmpireCraft Bug Report <onboarding@resend.dev>",

                to: [
                  // 入库副本里去掉了收件地址；Cloudflare 后台的现行版写死的是作者邮箱
                  env.REPORT_TO || "author@example.invalid"
                ],

                subject:
                  `[EmpireCraft Bug] ${empirecraftVersion} - ${reportId}`,

                html: `
                  <h2>New EmpireCraft Bug Report</h2>

                  <p>
                    A player has submitted a new
                    EmpireCraft bug report.
                  </p>

                  <table>
                    <tr>
                      <td><strong>Report ID</strong></td>
                      <td>${escapeHtml(reportId)}</td>
                    </tr>

                    <tr>
                      <td>
                        <strong>
                          EmpireCraft version
                        </strong>
                      </td>
                      <td>
                        ${escapeHtml(
                          empirecraftVersion
                        )}
                      </td>
                    </tr>

                    <tr>
                      <td>
                        <strong>
                          WorldBox version
                        </strong>
                      </td>
                      <td>
                        ${escapeHtml(
                          worldboxVersion
                        )}
                      </td>
                    </tr>

                    <tr>
                      <td>
                        <strong>
                          Report time
                        </strong>
                      </td>
                      <td>
                        ${escapeHtml(reportTime)}
                      </td>
                    </tr>

                    <tr>
                      <td>
                        <strong>
                          Files
                        </strong>
                      </td>
                      <td>
                        ${savedFiles}
                      </td>
                    </tr>
                  </table>

                  <p>
                    The report has also been
                    permanently saved in
                    Cloudflare R2.
                  </p>
                `,

                attachments:
                  emailAttachments
              })
            }
          );

        const emailResult =
          await emailResponse.text();

        if (!emailResponse.ok) {
          throw new Error(
            `Resend HTTP ${emailResponse.status}: ${emailResult}`
          );
        }

        emailSent = true;
      }
      catch (error) {
        emailError = String(error);

        console.error(
          "Email notification failed:",
          error
        );
      }

      // Important:
      // Even if email fails, the bug report
      // has already been safely stored in R2.

      return json(
        {
          success: true,
          reportId,
          savedFiles,
          emailSent,
          emailError
        },
        200
      );
    }
    catch (error) {
      console.error(error);

      return json(
        {
          success: false,
          error: String(error)
        },
        500
      );
    }
  }
};


function arrayBufferToBase64(buffer) {
  const bytes =
    new Uint8Array(buffer);

  const chunkSize =
    0x8000;

  let binary = "";

  for (
    let i = 0;
    i < bytes.length;
    i += chunkSize
  ) {
    const chunk =
      bytes.subarray(
        i,
        Math.min(
          i + chunkSize,
          bytes.length
        )
      );

    binary +=
      String.fromCharCode.apply(
        null,
        chunk
      );
  }

  return btoa(binary);
}


function escapeHtml(value) {
  return String(value ?? "")
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;")
    .replaceAll("'", "&#039;");
}


function json(data, status) {
  return new Response(
    JSON.stringify(data),
    {
      status,

      headers: {
        "Content-Type":
          "application/json; charset=utf-8"
      }
    }
  );
}
