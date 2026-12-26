# 知墨数学上架微软商店（Microsoft Store）完整步骤

当前状态：打包脚本与材料已备好（`packaging/msix/`、`scripts/build-msix.ps1`、
`store/`、`docs/privacy.html`），只差开发者账号与应用标识。

## 一、注册开发者账号（作者本人操作，约 15 分钟）

1. 打开 https://storedeveloper.microsoft.com ，点「Get started for free」。
   务必从这个新入口进，旧入口可能还显示收费流程。
2. 选 **Individual（个人）**，用个人 Microsoft 账号登录。
   注意：个人账号以后不能转企业账号；发布者显示名将是你的姓名「高洪吉」，
   与应用内作者信息一致，没问题就选个人。
3. 身份验证：拍身份证件 + 自拍，按页面提示在手机上完成。
4. 注册免费（原 19 美元已取消），不需要信用卡。

## 二、预留应用名，拿到 Identity / Publisher

1. 进入 Partner Center（https://partner.microsoft.com/dashboard ），
   「应用和游戏 → 新建产品 → MSIX 或 PWA 应用」。
2. 输入名称「知墨数学」预留（若被占用，备选：知墨数学课堂版 / ZhiMo Math）。
3. 打开该产品的「产品管理 → 产品标识」，记下三项：
   - **Package/Identity/Name**（如 `12345GaoHongji.ZhiMoMath`）
   - **Package/Identity/Publisher**（如 `CN=XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX`）
   - **Publisher display name** 应为「高洪吉」，与清单一致
4. 把前两项填到 GitHub 仓库变量（Settings → Secrets and variables → Actions →
   Variables → New repository variable）：
   - `MSIX_IDENTITY_NAME` = Package/Identity/Name
   - `MSIX_PUBLISHER` = Package/Identity/Publisher
   这两项不是密钥，用 Variables 即可，不要写进代码仓库文件。

## 三、云端出 MSIX 包

1. GitHub 仓库 Actions 页 →「构建 Windows 安装包」→ Run workflow，
   勾选「同时构建微软商店 MSIX 包」。
2. 构建完成后在运行详情页 Artifacts 区下载 `zhimo-math-msix`，
   解压得 `zhimo-math_1.1.3.0_x64.msix`（未签名，正常，商店会重签名）。
3. 本地先自测（可选但推荐）：用
   `scripts/build-msix.ps1 -IdentityName ... -Publisher ... -SignForLocalTest`
   出自签名包，证书导入「本地计算机 → 受信任的人」后双击安装，
   验证启动、导入 PDF、书写、导出、卸载。**自签名包不能提交商店。**

> 注意：`.github/workflows/build-windows.yml` 的修改需经作者浏览器更新到
> GitHub（Muse 的 GitHub 集成无 workflow 写权限），更新后手动触发才有 MSIX 选项。

## 四、Partner Center 提交

按 `store/listing-zh-CN.md` 逐项填写：分类（教育）、年龄分级问卷、
商店列表（描述/关键词/截图）、隐私政策 URL
（https://ghj199212.github.io/zhimo-math-v2/privacy.html ）、
支持联系方式。上传 MSIX 后提交认证，一般数个工作日。

认证注意事项：
- **runFullTrust 受限能力**：提交时必须填写用途说明，草稿见
  `store/listing-zh-CN.md`「审核备注」，原样粘贴即可。
- 应用不联网、未声明 internetClient，隐私问卷如实选「不收集个人信息」。
- 截图必须用真实界面截图（见 `store/screenshots/README.md`），
  占位图提交前务必替换。
- 每次更新提交：版本号四段式递增（如 1.1.4.0），清单 Version 由脚本
  自动取 tauri.conf.json 版本 + `.0`，改应用版本即可。

## 五、MSIX 版与直装版（NSIS）的差异

- **数据目录**：应用用 Tauri `app_data_dir()` 存笔记库。直装版在
  `%APPDATA%\com.zhimo.math\library`；MSIX 版被系统重定向到
  `%LOCALAPPDATA%\Packages\<IdentityName>_<hash>\LocalCache\Roaming\com.zhimo.math\library`。
  两个版本数据互不相通，用户从直装版迁到商店版需重新导入课件
  （或手动拷贝 library 目录）。卸载商店版会一并删除其数据目录，
  重要笔记请先导出 PDF 备份——商店描述中已提示。
- **安装/更新**：商店版由商店签名与自动更新，不再弹「未知发布者」；
  直装版继续走 GitHub 下载，两条渠道可并行。
- **WebView2**：MSIX 无法把 WebView2 Runtime 作为框架依赖声明，
  依赖系统 Evergreen Runtime（Win11 自带；Win10 多数已随更新/Edge 安装）。
  极少数无 WebView2 的机器首次启动会失败，商店描述的系统要求中已注明
  需 Windows 10 1809+ 且建议装有 Edge。
- **文件访问**：runFullTrust 下与直装版一致，用户经文件对话框选的
  PDF/图片可正常读写，导出路径不受沙箱限制。
