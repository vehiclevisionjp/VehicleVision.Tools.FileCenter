# ローカルLinuxコンテナによるQA

vFileCenterの本番配備先はAzure PaaS（App Service前提）。Dockerは本アプリの本番要件ではない。Azure向けの構成・永続化・権限・証明書は[Azure手順](azure-storage.md)を参照する。

`tests/containers/Dockerfile`は、Linuxでのビルド・回帰・合成HTTP・画面確認に使うローカルQA資材。Azureへのコンテナ配備指示や、オンプレ本番構成のテンプレートではない。SDK/runtimeはdigestを固定し、実環境の設定・鍵・データはcontextから除外する。

```sh
# Linuxのユニット/認証回帰
docker build -f tests/containers/Dockerfile --target verification -t vfilecenter-qa-verification .
# HTTP/画面確認用の使い捨てアプリ
docker build -f tests/containers/Dockerfile -t vfilecenter-qa .
```

フロントの生成資産は先に検査・生成する。イメージのアプリは非rootで動作し、`FILECENTER_DATA_ROOT`へ合成データを外出しする。ネットワーク不要の検証は`--network none`を使う。ブラウザ確認が必要な場合だけ、重複調査済みのvCommonローカルQA用subnetから一時user-defined networkを作り、公開ポートはホストのloopbackに限定する。既存Docker既定network・daemon・本番networkは変更しない。

テスト用volume/フォルダは空の合成領域として作り、既存ユーザーの`Local/`・Blob・DB・証明書・接続JSONをmountしない。生成された初期パスワード・受付URL・削除コード・TOTP秘密は、コミット・ドキュメント画像・成果物へ含めない。試験後は専用container/network/volumeを撤去する。

イメージ内Coresには上流からの公開サンプルPKI起動テスト資材が含まれる。これは実環境の証明書ではなく、秘密PFX/鍵のcontext除外を解除するものでもない。

この検証はAzure App Serviceの入口・実GWS・RBAC・Key Vault・Blob/SQL/Redis・WAF・復元の実機受入を代替しない。Windowsでアプリ制御ポリシーによりCores DLL実行が拒否される環境でも、そのポリシーを変更せずLinux側で検証できる。
