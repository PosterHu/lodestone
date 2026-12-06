local-libs — 手工补件的放置目录
==================================

用途：当某个依赖库在所有可达的 Maven 源上都 404 时，把手工下载的
jar 放进来，安装流程会在联网下载之前优先使用它。

当前需要的一个文件
------------------
  文件名: JarJarFileSystems-0.4.0.jar
  坐标   : net.neoforged:JarJarFileSystems:0.4.0
  SHA1   : ef7e5716525bbe50c784a362f9393457a33e6daf

直接放在本目录下即可（裸文件名），不需要建 net\neoforged\... 子目录。
放整条路径 local-libs\net\neoforged\JarJarFileSystems\0.4.0\ 也可以。

为什么需要它
------------
NeoForge 1.20.4 的安装清单固定引用 JarJarFileSystems:0.4.0。
实测 BMCLAPI / 阿里云 / 腾讯云 / 华为云 / USTC / Maven Central / JitPack
全部返回 404，官方源 maven.neoforged.net 在本机被解析到了错误地址且
直连被重置。同坐标的 0.4.1 存在，但 SHA1 不同，不能替代。

校验方法
--------
在 PowerShell 里执行：

  Get-FileHash "C:\Users\Administrator\mcwork\Lodestone\local-libs\JarJarFileSystems-0.4.0.jar" -Algorithm SHA1

结果必须是：
  EF7E5716525BBE50C784A362F9393457A33E6DAF

若不一致，安装流程会拒绝使用该文件（校验不符），并如实报错，
不会拿错误的 jar 冒充。这是刻意设计：宁可失败，也不安装来路不明的库。