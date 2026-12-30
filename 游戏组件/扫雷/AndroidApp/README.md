# 深空排雷 Android

这是 V0.18 的独立 Android 应用工程。游戏页面作为 `app/src/main/assets/index.html` 打包进 APK，通过 Android WebView 渲染；没有浏览器地址栏、网络权限或在线资源，游戏与设置保存在本机。

## 构建

- 使用 Android Studio 打开 `AndroidApp` 文件夹。
- 安装 Android SDK Platform 36，并使用 JDK 17、Gradle 8.13 / Android Gradle Plugin 8.13.2。
- 选择 `app` 的 debug 构建，APK 输出到 `app/build/outputs/apk/debug/app-debug.apk`。

此封装沿用 V0.18 的 HTML/CSS/JavaScript 玩法，只增加轻量 Java Activity 和 AndroidX WebKit 资源加载器。Android 官方建议用 `WebViewAssetLoader` 提供 APK 内本地页面；此实现关闭 file/content 访问，不加载外部页面。

触屏规则：单击揭开（约 270 ms 内等待第二击）、双击插旗、长按插旗。教学或外挂开启时出现拖动球；拖动球模拟鼠标悬停，点按模拟鼠标中键。两种模式不能同时开启。
