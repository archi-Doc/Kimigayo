# Raw ポインタを借用検査の対象外にする（C案）— 修正計画・作業計画

- 日付：2026-12-01 起案。2026-12-02 改訂（第2レビューとオーナー決定 Q1〜Q5 を反映。続いて第3レビューの3点を反映）。§12 にレビュー記録
- 対象：PLAN G1648、G1136（同根）と、raw ポインタの Loan 追跡全般
- 状態：取り込み済み（2026-12-06、オーナーの指示で閉じた。原文「draft/Changes に「取り込み済み」として移してください」）。§6.1 の全単位と、C1c から分かれた C1d が着地した。最後の U10 は W-479（2026-12-05、dev `0466f327a`）。採用は 2026-12-02（O-603。原文「計画書を適用し、設計・実装を進めてください。」）で、オーナー判断はすべて決定済み（§10）。各項目の処置は INTEGRATED の 2026-12-06 の項にある。
- 基準：dev `183128e84`（調査用 worktree `bin/worktrees/claude-g1648`、ブランチ `claude/g1648-for-slot`、変更なし）

## 1. 要約

`for x in c@uniq` で、要素に Origin のない raw 層を持つコレクションを回すと、正しいプログラムが `ComparisonLoanConflict_Kd` で拒否される（G1648、G1136）。原因は、raw ポインタを通した Loan 追跡の仕組みにある。具体的には SPEC 5.2.1 の保持規則、5.7 の Calls、15.6.4 の raw 層規則と、それを実装する A5（借用検査）・Binding。

オーナーは「raw または unsafe で安全性に穴が空くのは許容する」と決め、C案を採用した。C案の中身は次の4点。

- raw ポインタの値は Loan を運ばず、保持者を指さない。本体の中では、raw を通した読み書きを追跡しない。呼び出しの保持は、今までどおり呼び出し先のシグネチャと引数の型で決め、本体は読まない（§4.1）。
- raw 層は Origin を持たない。残すのは所有の印 `raw/T during self` だけで、書けるのは struct・enum の inline storage（Field、その中の Tuple・固定長配列の要素、Case payload）だけ。ほかの raw の `during`（`raw/T during o`、`raw/T during static`、メソッドの署名と本体の `during self`。そこでの `self` は受け手の Origin）と claim `E@(raw/U during …)` はエラーにする（Q5）。自由関数の署名、型引数の中、pointee の層の `during self` は、今の SPEC でもエラー。
- 所有層に `null` リテラル以外を書くには unsafe の文脈が要る。claim の代わりの印で、ポインタの provenance の記憶域を保持値が所有し、ほかに所有者がいない、という約束になる。約束は所有についてで、アクセス経路は制限しない（Q2）。
- unsafe の文脈を含む本体は、安全なコードが与えうるすべての入力で自分の契約を守る義務を負う（検査しない）。例外として、安全なコードが一つの Kotonoha の中のアクセス領域 D の中からしか破れない事実（D の関数が文書にした前提、D だけが書ける Field の値）には頼ってよく、D のコードが、その Field への書き込み、D の中の呼び出し、D で作った関数値を通した呼び出しのすべてでそれを守る。これが、検査規則（`UnretainedRawStore_Kd`）の代わりになる。

ポインタ演算（変位）は、今までどおり unsafe の文脈が要る。

G1648・G1136 は、追加ではなく削除で解決する。削減の見込みは A5 で約 3,000〜4,000 行、Binding で約 2,500〜3,500 行（§5.2）。

注意：Rust に似ているが、Rust より弱い。Kimigayo の Origin は Loan を生かさない（SPEC 15.6）ので、raw ポインタの pointee 型に書かれた Origin も Loan を守らない。Rust では `*mut &'a T` の `'a` が借用を守る。

## 2. 経緯と決定

1. G1648 を調査し、G1136 と同じ原因であることを確認した（§3）。
2. 原因は3つあった（C1〜C3、§3.2）。O-453 (b)（SPEC 5.2.1 の「その Place の Loan は保持しない」、コミット 0675459d3。DECISIONS の項目はない）は、そのうち1つの帰結を塞いだ例外だった。
3. オーナーの方針（2026-12-01、原文）：「rawまたはunsafeで、安全性に穴が空くのは許容します。その方針で、さらに仕様を簡略化、実装をシンプルにできる方法がないか、検討してください。」
4. 3案（A：呼び出しの raw 保持だけ廃止、B：raw を借用検査から外す、C：B に加えて `during o` を廃止）のうち、オーナーが C案を決定した（原文）：「C案で決定します。」
5. 第2レビュー（2026-12-01、オーナーが外部のレビューを提示）の指摘①〜④と Buffer の検証案を精査し、改善案を出した（§12.2）。
6. オーナーは記法について「記法は raw/T のみ（raw/T during self はエラー）、はいかが？」と問うた。非所有の raw Field が大半で、所有の印をなくすと利用者の汎用コンテナが健全に書けなくなるため、`during self` を宣言にだけ残す案を推奨した（Q5）。
7. オーナーの決定（2026-12-02、原文）：「推奨案でOKです。」「また、他の推奨提案も全て採用します。」これで Q1 (a)、Q2 (d)、Q3 (a)、Q4 (a)、Q5（宣言にだけ残す）と、第2レビューへの改善案がすべて決まった（§10）。
8. 第3レビュー（2026-12-02、オーナーが提示）の3点（所有の約束とアクセス経路、private な constructor の契約の境界、I11 の基準）を精査し、どれも妥当と判定して反映した（§12.3）。
9. その反映を独立レビューに通した（判定 REVISE。blocking 2件、should-fix 4件、nit 2件）。すべて反映し、確認ラウンドで APPROVE を得て、残りの should-fix・nit も反映した（§12.4）。契約の境界は `Body(C)` から「一つの Kotonoha の中のアクセス領域 D」に広げ、所有の終わりと解放の責任を明文化した。own step の authority の制限の削除（§10 Q3 の補足）は、オーナーに確認した。
10. オーナーの決定（2026-12-02、原文）：「削ってください」。own step を通したポインタの authority の制限を、所有層と object payload の両方について削る（§10 Q3 の補足）。

## 3. G1648・G1136 の調査結果

### 3.1 症状と再現

```kimi
func g()
    var zs: Array<raw/u64> = [Raw.allocate<u64>(1)]
    for z in zs@uniq
        z@follow = Raw.allocate<u64>(1)

g()
```

- 基準での結果：`ComparisonLoanConflict_Kd` が `var zs`（2:5、`zs` の破棄）に出る。borrow は `zs@uniq`（3:14）で、Loan を保持する値は `for`（3:5）。PLAN G1648 の行は「`for` (3:5) で記録」としているが、記録の位置は 2:5 で、3:5 は Loan の証人。
- ループ本体の書き込みは無関係。本体が `let y = 1` でも、`var it = zs.iterateUniq(); let o = it.next()` だけでも同じ記録になる。
- 同じ記録になるもの：
  - Closure 内の双子（3:9）
  - 固定長配列 `[1 of raw/u64]`、struct 内の Array、`Array<(raw/u64, i32)>`、`Array<Array<raw/u8>>`、`Dictionary<i32, raw/u64>`
  - G1136 の p06（`struct Bare { arr: [2 of raw/u8] }`）
  - O-453 の `reset`（fl_plain、`drop` 付き）
- 通るもの：`Array<u64>`、`Array<ref/i32>`、`zs@ref` の反復。
- 結論：Array 固有の問題ではなく、G1136 と同根。

### 3.2 根本原因（現行仕様の下で）

`next` の書き込み（receiver 出力）の配送を一時的なトレースで追った（計測コードは削除済み）。

- Binding が公開するレコードは SPEC どおりだった：`raw/u64`（要素）→ Chain、`u64`（pointee）→ None。
- A5 は Loan L0（`zs@uniq`）を2か所に配送していた。
  - `it` から L0 を経由して `zs` へ。L0 の Place 型 `Array<raw/u64>` に一致するエントリがないので、レコードは All（Chain）。
  - `it` から Φ_W（E を書き込み可能に指しうる印）を経由して E（本体が所有しないストレージ）へ。レコードは All。

| 原因 | 層 | 内容 | 根拠 |
| --- | --- | --- | --- |
| C1 | SPEC | 転送操作の規則（R4-M131）が `next` の保持を、汎用シグネチャではなく T を具体化した型で読む（`OutputRetention.Kept = null`）。汎用の本体では持ちえない T の内部への到達範囲が認められる | 同じシグネチャの利用者関数 `step<E>(it: uniq/ArrayUniqIterator<E>)` は G1648 の形を受理し、`next` は拒否する |
| C2 | A5 | E への経路（Φ_W からの書き込み、`DeclaredUnowned`、`ReadDeclared` の Unstated 分岐）が、呼び出し先から見えない層、型引数の層の pointee による制限、Origin が覆う範囲を無視して All を渡す。保持者の状態が位置を持たない平坦な集合であることも一因 | `step<E>` でも v05・v06 は拒否される。呼び出し先自身の型で読む呼び出しに限ってこの3経路を止めると受理され、SPEC の汎用の誤り例は誤りのまま（使い捨ての実験） |
| C3 | SPEC（A5 未実装） | 引数単位の保持（「Origin 単位ではない」）と転送規則により、要素ストレージが Subject の読み取りが運ぶ Loan（Subject Loan を含む）を保持する。O-453 (b) がこれを除外しているが、A5 は実装していない | E と `zs` の両方から L0 を外すと、G1136 の双子はすべて受理される（使い捨ての実験） |

実験のまとめ（どれも使い捨て。基準のコードは変更していない）：

| プログラム | 基準 | E から L0 を外す | E と `zs` から外す |
| --- | --- | --- | --- |
| G1648 本体 | 拒否 | 受理 | 受理 |
| ループ後に `usep(zs[0])` | 3件 | 2件 | 受理 |
| fl_plain | 拒否 | 拒否 | 受理 |
| p06 | 拒否 | 受理 | 受理 |

### 3.3 O-453 (b) の位置づけ

SPEC には「呼び出しのアクセス経路は格納物ではない」という考え方が、3か所に別々の例外として書かれている。

- 15.6.4「書き込みに使った引数自身の値は保持しない」
- 5.2.1 の self-link
- 5.2.1 の O-453 (b)

O-453 (b) は C3 の帰結を Place 単位の例外で塞いだもので、E 側（C2）、汎用シグネチャ（C1）、パラメータの参照先（v01）は残る。現行仕様のまま直すには新しい仕組みが3つ要り、それでも v05・v06 は SPEC どおり拒否のまま残る（付録 A）。

### 3.4 C案での解消

C案では raw 層は何も保持しない。`next` が raw の要素や要素の先に何を書いても、Loan は残らない。Subject Loan を生かすのは次のものだけになる。

- イテレータの Field（`ArrayUniqIterator` は `Loan<uniq/T during source>`、`Kimi.Iteration.borrowing` は `uniq/I` の Field）
- 外へ出た項目 `uniq/T`

これは SPEC 14.6.2「Subject Loan は、イテレータか外へ出た項目が必要とする間だけ生きる」どおりで、C1〜C3、O-453 (b)、self-link、R4-M131 の raw 部分はすべて不要になる。

## 4. 新しいモデル（C案）

### 4.1 規範の中核（SPEC 文の草案）

単位 S1〜S3（§6）で全文の old/new 対を作る。中核は次のとおり。

> **Raw pointers and ownership analysis.** A raw pointer is outside ownership and lifetime analysis (§15) within a body: its value carries no Loan and reaches no holder, and a read, write, Take or borrow through it keeps no Loan live and makes no storage retain anything. `P@raw` and conversions between raw pointer Types need no unsafe context; `P@raw` accesses `P` as a shared borrow that ends at once (§5.4). A displacement needs an unsafe context as before (§5.3). A pointer's validity is the obligation of the code that dereferences it, under §5.2.1's access conditions, which are conditions for defined behavior and are not checked; §5.2's punning rules stay such conditions.

> **Calls.** What a call makes the caller's storage retain is decided by the callee's signature and its arguments' Types (§15.6.4), never by its body. An owning raw layer's pointee counts as stored content of the holding value, so a call that may write the holding value may retain there what that value's Type admits: for `b: Buffer<ref/i32>`, `b.push(x@ref)` retains `x`'s Loan in `b`, and `x = 2` is an error while `b` or a value read from it is used. That the body stores no more than this is its obligation (Unsafe bodies keep their contracts).

> **Owning raw layers.** A raw layer states no Origin. A raw layer in the inline storage of a struct or enum (a Field, a Tuple or fixed-array element there, a Case payload) may be declared owning, `raw/T during self`: its pointee is stored content of the holding value of any Type (§15.3.5; DECISIONS BU-91), so values stored there keep their Loans in the holder of the owning value, and the holding Type is not Copy. `during` on a raw layer anywhere else, or naming anything but `self`, is an error.

> **Writing an owning layer.** (Q2 (d)) A write to an owning layer's Place of a source other than a `null` literal, also as an element of an enclosing Tuple or fixed-array Place or as a Case payload, needs an unsafe context; an exclusive borrow of the Place (also as an argument of `exchange`, `swap` or `replace`) is an error. Such a write gives the holding value ownership of the storage within the pointer's provenance (§5.2) while the layer holds that pointer, until the layer is next written or taken from or the holding value ends; the writer has that ownership to give (for example, the pointer came from `Raw.allocate` and no other value owns the storage). Meanwhile no other value owns it: only code acting for the holding value (its constructor or `drop`, or code given the value, a borrow of it or of a value holding it, or a pointer to either, also through references such code lends) releases the storage or ends or takes values placed in it, and code other than `drop` that releases it writes the layer again before the holding value is next used. The promise concerns ownership, not access paths: each access to the storage meets §5.2.1's conditions whatever pointer it uses, the written pointer and others formed before the write included, and a release meets `Raw.release`'s conditions (§5.6). Breaking the promise is undefined behavior.

> **Borrowing a raw Place.** `(*p)@ref` and `(*p)@uniq` form a reference whose referent is a fresh anchor (§3.4.2) for a new Loan; the reference carries that Loan alone. Its Origin is fitted to its destination, and that the borrow's accesses meet §5.2.1 while it is used is the obligation of the code that forms it.

> **Values read through a raw pointer.** (Q1 (a)) A value read through a raw pointer carries no Loan or holder; what it refers to is the obligation of the code that read it. Its Type does not show that a lender is protected: a safe API that returns such a value, or a value derived from it, states the dependency by a `Loan<…>` Field, an owning layer or a safe reference.

> **Unsafe bodies keep their contracts.** A function, constructor, accessor, `drop` or Closure whose body has an unsafe context keeps its contract for every input that safe code can give it (an unsafe function: for every input that meets its safety contract): through storage it reaches it stores only values its contract lets the call retain there (§15.6.4), it forms no result its contract does not admit, and it relies on no fact that safe code can break, except facts that safe code can break only from within one access domain D within a single Kotonoha (§9.4.1): preconditions that a function whose effective domain is D documents with the `safety` item, and the values of Fields writable only in D. D's code answers for those facts at every write of such a Field, every direct call in D and every call through a function value formed in D. Any other function that cannot keep its contract for some inputs is an unsafe function (§7.6). Since a constructor cannot be unsafe, a constructor that adopts a caller's pointer is private or internal and documents the precondition, and a public unsafe function states it as its safety contract and calls the constructor; that call needs no unsafe context, since the constructor is not an unsafe function. The compiler does not check this; a body that breaks it makes its callers' programs undefined, safe code included, and safe code in D that breaks a fact D answers for causes undefined behavior (§5's introduction states this exception).

### 4.2 残すもの・消すもの

| 項目 | C案 |
| --- | --- |
| raw ポインタの形成（`P@raw`、変換） | 残す（安全な操作）。`P@raw` はすぐ終わる共有借用として検査する。値は Loan もアドレスも運ばない |
| 変位（`p + n`、`p - n`、`p += n`、`p -= n`） | 残す。従来どおり unsafe の文脈が要る（§5.3 の未定義動作の条件が変位自体にあるため） |
| raw の参照外し（`*p`） | 残す（unsafe）。読み書きは追跡しない |
| `raw/T during self`（記法改訂後は `raw{self}/T`） | 残す。Origin ではなく所有の印。書けるのは struct・enum の inline storage だけ（Q5）。中身は任意の型の格納内容（BU-91）、Copy 不可、OwnedOrigins |
| 所有層への書き込み規則（5.7 Writing a Field、R4-M110） | Q2 (d)：`null` リテラル以外の書き込みは unsafe の文脈が要る。排他借用はエラー。型の本体の内外を区別しない。書き込みの約束は所有（ほかに所有者がいない）で、アクセス経路は制限しない。R4-M110 の要素ごとの規則（Tuple・固定長配列で包む Place、Case payload、Move は読み）は、「`null` だけ」を「`null` リテラル以外は unsafe」に読み替えて残す |
| 呼び出しの保持（シグネチャと引数の型による判定、15.6.4） | そのまま。所有層の pointee は格納内容として数える（§4.1 Calls） |
| `raw/T during o`、`raw/T during static`、メソッドの署名と本体の `during self`（受け手の Origin）、claim `E@(raw/U during …)`（`self` の claim を含む） | 廃止（エラー、Q5）。自由関数の署名、型引数の中、pointee の層の `during self` は今もエラー |
| `Loan<T>` Field、安全な参照、管理型（Array、Slice、Dictionary）の規則 | そのまま |
| Slice の選択（MirBuilder の `MirRvalue.Storage`、raw の Ref として扱われる） | 安全性は `RawSlice` の裏付けオペランド（R4-M40、R4-M63）に依存するので残す。アドレス追跡は削る |
| SPEC 5.2.1 の条件1〜5 | 未定義動作の条件として残す。条件3の3つの制限のうち、1つ目は「past a shared layer」の部分だけ残し、「past a raw pointer whose Origin keeps only shared Loans」と、派生ポインタの列の「fits that drop the Origin」を削る。2つ目（Origin の authority）は削る。3つ目（own step を通したポインタの authority と Warning）は削る（所有の約束はアクセス経路を制限しない。§10 Q3 の補足）。条件4の「raw pointers included through the holders they reach」は削る。条件5（到達で定義）は、本体が追跡できない値という形に書き直す |
| SPEC 5章の冒頭「Safe code alone never causes undefined behavior.」 | アクセス領域 D の安全なコードが、D の守る事実を破る場合を除く、と改める（§4.1 Unsafe bodies keep their contracts） |
| 5.2.1「Retained dependencies」、self-link、O-453 (b) | 削除。代わりに §4.1 の「Calls」と「Unsafe bodies keep their contracts」 |
| 5.7 の Origin 表、Fits and claims、Authority の Origin 部分、Calls | 全廃（raw 層に Origin がなくなるので、raw の fit・claim・Origin 関係エラーの規則が消える） |
| 5.7 の Slots and ownership、Writing a Field | 所有層の節として書き直す（§4.1 の Owning raw layers と Writing an owning layer） |
| BU-91 | 一部を廃止。Origin のない raw 層の pointee を Admitted とする部分は廃止、`during self` の中身の fit は残す。位置の判定 `SelfAdmitted`（R4-M154 の Q2 (a)）も残す |
| 15.6 の Addresses、raw 到達、punned read、raw 由来の Φ_E | 削除。E は、安全な参照で届く本体外のストレージ（パラメータの参照先、static）だけになる |
| 15.6.4 の raw 部分 | 削除・書き換え：raw 引数の保持、raw 層の規則（rule A、合成、転送の絞り込みの raw 部分）、抽象値の item 4、raw の例文 |
| own-step 警告（`OwnStepDeparture_Kd`） | 削除（Q3 (a)）。own step を通したポインタの authority の制限（5.2.1 条件3の3つ目）も削る（§10 Q3 の補足） |
| 格納規則（`UnretainedRawStore_Kd`） | 削除 |
| pun 規則（R4-M198 ほか）と、その `Unsupported_Kd` の制限 | 削除 |

### 4.3 安全性の境界と許容される穴

**守るもの**：raw ポインタを参照外ししない安全なコードは、呼び出す unsafe 入りの関数（ライブラリを含む）が §4.1 の契約義務を守る限り、すべての保証を保つ。安全なコードは必ずライブラリの unsafe 入りの関数を呼ぶので、この条件が実質的な境界になる。そのため、ライブラリの監査（単位 A0）を、受理を動かす最初の単位より前に行う。

**呼び出し側で検査するものと、実装者が保証するもの**（§4.1 Calls）：

```kimi
func example()
    var x: i32 = 1
    var b = Buffer<ref/i32>.init(capacity: 1)   // SPEC 5.6 の Buffer（data: raw/T during self）
    b.push(x@ref)
    x = 2                         // エラー：push のシグネチャと Buffer の型から、b が x の Loan を保持する
    let item = b.get(index: 0)
    inspect(item)
```

- `x = 2` を拒否するのに、コンパイラーは `push` の本体を読まない。`self.data + self.length` の行き先も復元しない。
- `push` の実装者が x への参照を無関係な static 領域にも格納すれば、それは unsafe 入りの本体の契約違反になる。
- `get` が健全な理由：本体の `self.data[index]@ref` の結果の Origin は戻り値型（`during self`）に合わせられ、呼び出し元はシグネチャから b の借用と中身の Loan を保持する。

**所有の引き受け**（Q2 (d)）：所有層に `null` リテラル以外を書くには unsafe の文脈が要る。任意の raw ポインタを引き受ける API は、private か internal な constructor と public な unsafe 関数の組で書く（constructor は unsafe にできない）。

```kimi
struct Buf
    let data: raw/u8 during self
    /// - safety: pointer は Raw.allocate の結果で、ほかに所有者がいない。
    init(pointer: raw/u8)                        // private：Buf の本体の呼び出しがすべて前提を満たす
        unsafe => self.data = pointer            // 所有の引き受け（unsafe が要る）
    /// - safety: pointer は Raw.allocate の結果で、ほかに所有者がいない。
    public unsafe func adopt(pointer: raw/u8) -> Buf
        return Buf.init(pointer: pointer)        // init は unsafe 関数ではないので unsafe は要らない
    drop => unsafe => Raw.release(self.data)
```

- `adopt` の safety 契約が、private な `init` の前提を呼び出し元に渡す。
- 前提を守るのは、`init` のアクセス領域 D（private なら `Buf` の本体）のコード。D の別の安全な関数が任意のポインタで `init(pointer:)` を呼べば、D のコードの契約違反になる。`Raw.allocate` の結果を渡すなら健全。
- `init` を internal にすると、D は Kotonoha 全体になり、Kotonoha のコードが前提を守る（ライブラリの `Storage.RefRemainder.init` の「caller's obligations」の形）。public にすると、Kotonoha の外の安全なコードが任意のポインタを渡せるので、契約違反になる。
- 同じ規則で、SPEC 5.6 の Buffer の `internal var length` にも頼ってよい。それを書けるのは Kotonoha のコードだけだから。

**所有の約束はアクセス経路を制限しない**：次の二つは、どちらも定義された動作になる。allocation は一つで、所有者も一つ、初期化も一度だけ。

```kimi
struct OwnedCell
    let data: raw/i32 during self
    public init()
        let p = Raw.allocate<i32>(1)
        unsafe
            self.data = p
            Raw.initialize(p, 42)                // 書き込みの前に作った p を使う：定義された動作
    drop => unsafe => Raw.release(self.data)
```

上の `Raw.initialize(p, 42)` を `Raw.initialize(self.data, 42)` にしても同じ。逆に、局所変数を指すポインタを所有層に書くと、書き込む側は渡せる所有権を持たないので約束違反になる。その後のアクセスをすべて Field 経由にしても変わらない（`drop` の `Raw.release` も、`Raw.release` 自身の条件に反する）。

所有が終わるのは、層を次に書き換えるか取り出すとき、または保持値が終わるとき。`drop` 以外で解放するコードは、保持値を次に使う前に層を書き換える。保持値を受け取ったコード、その借用か保持値を含む値の借用を受け取ったコード、それらへのポインタを受け取ったコードは、保持値のために動くとみなす（そのコードが貸した参照を通す場合も含む）。ライブラリの次の形は、どれもこの約束の下で定義された動作になる。
- `growArray`（Storage.kimi:463-470）と `grow`（DictionaryStorage.kimi:170-176）：raw の handle を通して、古い記憶域を解放して層を書き換える。
- `shrinkToFit`（DictionaryStorage.kimi:222-223、254）。
- `HeapBuffer.reserve`（Formatting.kimi:391-396）。
- `intoString`（Formatting.kimi:409-426）：層を取り出して、allocation を `string` に渡す。

逆に、`b@ref` を受け取った関数が `Raw.release(b.data)` を呼ぶと約束違反になる。`ref` を通しては層を書き換えられないので、`b` の `drop` が二重に解放するからで、責任はその関数の側にある。

**許容するもの**：
- unsafe の参照外し自体
- 契約を守らない unsafe 入りの関数（ライブラリ外の利用者コード）

**今日は保守的に守られていて、C案で健全でなくなる利用者 API の例**（作者は `during self` か `Loan<>` で依存関係を表す必要がある。raw から読んだ値の型は、貸し手が守られていることを示さない）：

```kimi
struct MyVec<T>
    var data: raw/T                 // during self なし：中身の Loan はどこにも保持されない
    var count: isize
    public func push(self: uniq/Self, v: T)
        unsafe => *(self.data + self.count) = v@move   // 契約義務違反（v の Loan が残らない）
```

```kimi
func get(w: ref/Wrap<raw/(ref/i32)>) -> ref/i32 during w
    unsafe => return *w.value       // raw から読んだ参照：保証は作者の責任
```

**例（基準ではエラー、C案では受理され、unsafe の行は未定義動作になりうる）**：

```kimi
func g()
    var y: i32 = 1
    let r = y@uniq
    let p = r@follow@raw      // p は r の借用から作ったポインタ
    y = 5                     // 基準：ComparisonLoanConflict_Kd（5:5）。C案：受理
    unsafe => *p = 7          // r の Loan は終わっているので未定義動作（作者の責任）

g()
```

**安全な API が raw の追跡に頼っていないことを確認した事実**：
- MirBuilder は raw の借用を Ref としては作らない。ただし Slice の選択の `MirRvalue.Storage` は raw の Ref として扱われ（MirForms.cs:97、MirBorrows.Loans.cs:149）、その安全性は `RawSlice` の裏付けで保たれている（§4.2）。
- Dictionary リテラルの `placeEntry` は `uniq/Dictionary<K, V>` を受け取る。
- Array、Slice、Dictionary は管理型（§22.1、§3.5.2、SETTLED「The managed Types as ordinary structs」）。保持の事実は §22.1 の表が直接述べ、`ArrayRepr.data` や `Handle.buffer` の `during self` を経由しない。利用者定義の型で所有層の経路を通るのは SPEC 5.6 の Buffer の形で、既存の検査は `MirBorrowsTest.Raw` の `ADuringSelfLayerReachesItsHolder` の `live` だけ。そのため I12〜I15 を加える（§7）。BU-91 の `during self` の部分は残す。
- ライブラリが所有層に書く箇所（`DictionaryStorage.kimi:176,254` の `(*handle).buffer = memory`、`Storage.kimi:458,470,518` の `(*handle).data = …`）は、どれも型の本体の外（group 関数）から raw の Place を通して unsafe の中で書いている。Q2 (d) はこれをそのまま受理する（型の内外を区別すると、これが拒否される）。
- ライブラリで raw 層に `during source` / `during target` を書く8つの struct（`WriteWindow`、`Utf8Writer`、`Text.FixedBuffer`、`RefRemainder`、`UniqRemainder`、`DictionaryRefRemainder`、`DictionaryUniqRemainder`、`UniqSlice`）は、すべて同じスロットの `Loan<…>` Field を持つ。raw の Origin を外しても、スロットは Phantom にならない。
- 独立レビューでも、安全なコードだけで健全性を破る反例は見つからなかった。

### 4.4 Origin 波括弧記法（2026-11-29）との関係

オーナーが合意済みの記法改訂（`2026-11-29 Origin Brace Notation.md`）は `during` を廃止し、raw の Origin を `raw{self}/T` と書く。

- C案では raw 層は Origin を持たず、`{self}` は inline storage の所有の印としてだけ書ける（Q5）。記法草案の §3.7、§5.11、§5.12、§6.1、§6.2、§6.9（SPEC 5.7）の raw 部分（`raw{o}/T`、`raw{static}/T`、claim）を削る。
- 適応（`@`）の外側の raw の例外（`q@raw{r}/U`。草案の §3.7、§6.11（SPEC 13.5.1）、§11 の行 28、§13 の 3）も削る。claim がなくなるので、raw も `ref`・`uniq` と同じく、外側の層に Origin を書けばエラーになる。
- 順序：C案の SPEC 改訂（`during` の綴り）を先に着地させる。記法改訂は後で、その綴りを書き換える。
- Syntax・Binding の raw Origin の廃止（単位 C1）は R7 の終了後に行い、記法改訂を待たない。C1 が先に着地すれば、記法改訂で書き換える raw の形は `during self` だけになる。

## 5. 影響範囲

### 5.1 SPEC・IMPL・その他の文書

| 文書 | 変更 |
| --- | --- |
| SPEC 5章の冒頭、5.2 | raw 追跡への言及を削る。unsafe の文脈が要る操作の列から claim を外し、所有層への `null` リテラル以外の書き込みを加える（ポインタ演算はそのまま）。「Safe code alone never causes undefined behavior.」にアクセス領域 D の例外を加える（§4.1）。punning の定義は未定義動作の条件として残す |
| SPEC 5.2.1 | 条件3の制限（Origin の部分、own step の authority と Warning。§4.2）、条件4・5、「Retained dependencies」段落（self-link、O-453 (b) を含む）、例文。§4.1 の Calls と契約義務の文を加える |
| SPEC 5.2.2 | 「結果はポインタが届くものも運ぶ」、anchored・anchoredPart の例文（エラー → 有効）。結果の Origin を合わせる文（§4.1 Borrowing a raw Place） |
| SPEC 5.3、5.4、5.5 | 変位の Origin、5.4 の表の `E@(raw/U during o)` の行と `P@raw` が Origin を述べる記述、5.5 の「conditions 2, 4 and 5」の参照。変位の unsafe 要件は変えない |
| SPEC 5.6 | `Raw.slice` の Origin、Buffer.init の claim を unsafe の書き込みに、BufferView.data を `raw/T` に、BufferView の authority の記述。説明文に get の健全性を加え、Buffer の後に §4.3 の呼び出しの例文（`b.push(x@ref)` の後の `x = 2` がエラー）を加える |
| SPEC 5.7 | 節を所有層の節に書き直す。Origin の表、Origins、Reading a Field の Origin 部分、Typed paths、Fits and claims、Authority の Origin 部分、Calls を削除。Writing a Field を Q2 (d) で、Slots and ownership を §4.1 で書き直す。例文：Lens、adopt、fill、fillFrom、viaWrap/viaPlain/throughField、pairs は削除か書き換え、Packet は (d) で書き直す |
| SPEC 3.1.2、3.3.2 | 文字列リテラルの `during static`。3.3.2 の `during` の付け先から raw を外し、inline storage の所有の印 `during self` だけを残す（表の `raw/ref/T during a` の行も） |
| SPEC 8.1、8.11.2 | raw の pair の行、効果の行（「raw accesses are compared with Loans」） |
| SPEC 13 | claim の行、13.5.1 の適応の `E@(raw/U during o)` の形 |
| SPEC 15.3.5 | raw 層の Origin の変性の文（raw 層に Origin がなくなるので削る。所有層の中身を格納内容として数える文は残す） |
| SPEC 15.6、15.6.1、15.6.2 | Holders の raw 部分、Addresses、punned read（例文 punnedRef）、raw 由来の Φ_E、15.6.1 の Liveness の例外、15.6.2 の共有アクセス |
| SPEC 15.6.4 | raw 引数の保持、raw 層の規則、合成、self-link、O-453 への参照、転送操作の raw 部分、抽象値の item 4 と raw の文、例文 oneLayer・twoLayers・Writer・later・laterAlloc・chain |
| SPEC 22.6 | foreign import の raw Origin |
| SPEC 付録 E（用語集） | Address、Claim、Holder、Raw pointer Origin |
| IMPL 21 | raw の `during` の行は `self` を表すので変更しない |
| LIBRARY.md | `Raw.slice` の行 |
| DIAGNOSTICS、`src/Kimi/Diagnostics/*.tinyhand`（Front の所有） | `UnretainedRawStore_Kd`、`OwnStepDeparture_Kd` の廃止、raw Origin の関係エラーの整理 |

SPECJ・GUIDE は明示の依頼があったときに更新する（AGENTS の Update scope）。

### 5.2 実装

| 領域 | 対象 | 規模（行） |
| --- | --- | --- |
| A5（全体を削除） | `MirBorrows.Addresses`（404）、`.Puns`（515）、`.PunKeys`（339）、`.PunTypes`（417）、`.OwnSteps`（270）、`.Storing`（486） | 約 2,430 |
| A5（一部を削除） | `.Reach`（1,277。raw の読み取り、`Unowned`、`OwnPointer`、`DeclaredUnowned`、合成、Chain の閉包）、`.Holders`（620。exposed 保持者、書き込みスロットの raw 部分）、`.Calls`（407。`Cover`、`KeepResult`、raw の untie）、`.CallRows`（218）、マーカー Φ_N・Δ・Φ_M、`MirLoanSets` の tier（Φ_M 用） | 約 1,000〜1,500 |
| MIR の型の事実 | `MirTypes.Holding`（`HoldsLoans` が raw 層を Loan の運び手と数える部分。`HoldsRaw` は 8.11.2 の static の authority 用なので要確認）、Storing だけが使う `MirTypes.Destruction` のメンバー、`MirSteps` と `MirOrigins` の raw の step 分類 | 約 200〜400 |
| Binding（保持） | `Binding.Retention.*`（計 4,779）のうち raw の行（rule A の Value 行と Chain 行、raw 引数の行、raw 層由来の untie、`Retention.Transfers` の raw 絞り込み）、`TyCtxt.Retention(.Calls)`（831）の対応部分、`RetentionKind.Chain` | 約 1,000〜1,500 |
| Binding（raw Origin） | `Binding.RawOrigins.*`（計 1,829）のうち、所有の印の判定と書き込み規則（Q2 (d)）以外。`RawClaim`（14）、`Binding.Conversions.Raw`（147）と `Binding.PlaceAuthority.Raw`（210）の一部、`TyCtxt.Raw`（367。`RawStep`、`RawMembers`、`StoredStep`。`MirTypes.Holding` も読む）、`Binding.Holdings` の raw 部分、pun 規則用の Place の事実（MirBorrows.cs の契約見出しが挙げるもの、C-189、C-211）。`SelfAdmitted`（`Binding.Holdings`、`Binding.RawOrigins.Steps`。R4-M154 の Q2 (a)）は残す | 約 1,500〜2,000 |
| Syntax・Binding（形成） | raw 層の `during` を inline storage の `self` だけに（ほかは Language エラー）、claim の形を廃止（記法改訂を待たない） | 小 |
| ライブラリ | raw 層の `during source/target/static` 20 行（`Formatting.kimi`、`Storage.kimi`、`UniqSlice.kimi`）を通常の `raw/T` に。`static` の claim（Formatting.kimi:189）も同様（L1）。Formatting.kimi:227 の `raw/(Text.FixedBuffer during target)` は FixedBuffer のスロットの束縛なので変えない。`self` の claim（Formatting.kimi:396。すでに unsafe の中）は、書き込み規則 (d)（C1a）の後に外す（L2）。`Loan<…>` Field はそのまま | 小 |
| アーキテクチャのラチェット | `ArchitectureRulesTest` の行・定数（削除したコンポーネントと語彙） | 小 |

規模はファイル単位の概算。正確な数は各単位のコミットで DECISIONS Q5 に従って示す。

### 5.3 テスト

- `raw/` を含むテストファイルは 180。raw 専用のクラス（計 10,861 行）は次のとおり：`MirBorrowsTest.HiddenWritable`、`.OwnSteps`、`.Puns`、`.Raw`、`.RawPositions`、`.Storing`、`.Unowned`、`RawAddressTest`、`RawPlaceAccessTest`、`RawPointerSyntaxTest`、`RawStorageTest`、`TyCtxtTest.PunFacts`、`TypeDagScalingTest.RawOrigins`。
- raw の保持によるエラーを期待する行は、受理の行に変えるか削除する。期待を変えるコミットには、オーナー決定（C案）と SPEC 改訂を理由として書く（AGENTS「期待値を弱めない」の例外条件）。
- テストの入力にある claim `@(raw/T during self)`（`MirBorrowsTest.Raw.cs:59,2772`、`RawStorageTest.cs:17` の Buffer 定数など）は、C1b で unsafe の書き込みに変える。
- 診断スナップショットでは受理への移動が多数出る。各単位で予想される移動を列挙する。
- テストの変更量は見込みに含める（§6.1 の各単位の見込みは、テストの変更を含む）。

### 5.4 DECISIONS・STATUS・PLAN

**DECISIONS の草案**（英語。Coordinator が採番して着地）：

> - **O-xxx / R9-Mxx Raw pointers are outside ownership analysis** (2026-12-01 and 2026-12-02; the owner's C plan: 「rawまたはunsafeで、安全性に穴が空くのは許容します。」「C案で決定します。」; the owning layer and the other recommendations: 「推奨案でOKです。」「また、他の推奨提案も全て採用します。」): a raw pointer's value carries no Loan and names no holder; within a body, a read, write or store through a raw layer retains and reaches nothing for A5, and a value read through one carries nothing (Q1 (a)). A call's retention is still decided by its signature and its arguments' Types, never its body. A raw layer states no Origin; the one form left is the owning layer `raw/T during self`, in the inline storage of a struct or enum only, whose pointee is the holding value's stored content of any Type; any other `during` on a raw layer and every claim `E@(raw/U during …)` are errors (Q5). A write of a source other than a `null` literal to an owning layer needs an unsafe context and promises that the holding value owns the storage within the pointer's provenance, with no competing owner, until the layer is next written or taken from or the holding value ends; only code acting for the holding value releases that storage or ends values in it, and code other than `drop` that releases it rewrites the layer before the value is next used. The promise does not restrict access paths: each access meets SPEC 5.2.1's conditions whatever pointer it uses, and a release meets `Raw.release`'s; an exclusive borrow of the layer's Place is an error (Q2 (d)). Displacement still needs an unsafe context. SPEC 5.2.1's access conditions are obligations of the code that dereferences, not checks, and a body with an unsafe context keeps its contract for every input safe code can give it, unchecked, except that it may rely on facts that safe code can break only from within one access domain D within a single Kotonoha (preconditions a function of D documents, Fields writable only in D), which D's code answers for at every write of such a Field and every call in D or through a function value formed in D; so a constructor that adopts a caller's pointer is private or internal and is called by a public unsafe function, and SPEC 5's "Safe code alone never causes undefined behavior" gains that exception. Removes the pun rule, the storing rule (`UnretainedRawStore_Kd`), the own-step Warning (`OwnStepDeparture_Kd`, Q3 (a)) and the own-step authority limit of SPEC 5.2.1 condition 3 (the owner, 2026-12-02: 「削ってください」), for owning raw layers and object payloads alike (its reason, a pointer reaching the holder it was read from, no longer holds), raw addresses and raw retention rows. Supersedes, in their raw parts: the SPEC sentence of O-453 (b) (commit 0675459d3), R4-M110 (its null-only writes, now unsafe writes; its exclusive-borrow error and element-wise reading stay), R4-M116, R4-M120, R4-M124, R4-M131, R4-M147, R4-M154 (its `SelfAdmitted`, Q2 (a), stays), R4-M183, R4-M190, R4-M195, R4-M198, R4-M235, R4-M238, R4-M242, R4-M245, R4-M249, R4-M250, R4-M252, BU-24, BU-30, BU-40, BU-46, BU-52, BU-91 (its unstated raw layer's Admitted pointee; the `during self` fit stays), BU-143, BU-145, BU-146, BU-189, BU-193 (final list in U0). Reason: safety holes reachable only through raw or unsafe code are accepted; tracking Loans through raw pointers cost most of A5's complexity and kept valid programs rejected (PLAN G1136, G1648). Rejected: an implicit owning `raw/T` (most raw Fields do not own, and views would promise ownership they lack); no owning layer at all (a generic container of Loan-carrying values over raw storage could not state its retention, and adoption would carry no mark); owning-layer writes free inside the Type's bodies (Q2 (a): adoption without a mark, and the library's group functions write through raw Places outside them); an ownership promise that restricts access paths (a pointer formed before the write could not initialize the storage, and an exclusive path grants no right to release); a `Body(C)` boundary for the facts an unsafe body may rely on (SPEC 5.6 Buffer's `internal` length and the library's internal remainders would break their contracts).

**STATUS**：Raw pointers 行を書き直す。既知の欠陥・制限の大半が消える。G416 への参照（STATUS の文中のみで、PLAN に行はない）も消える。

**PLAN**：
- G1648 を G1136 の行に統合する（同根）。
- raw・pun・address に言及する約 100 行を精査し、閉じるものを閉じる。候補：G1136、G1648、G549、G581、G598、G599、G692、G733〜G737、G785b、G148 (1)、G1301 の一部。各行は U10 で要精査。

**COMPILER_ARCHITECTURE・CODEMAP・DIAGNOSTICS**：削除したコンポーネント、語彙（マーカー）、所有者とテストの行、廃止するコードの行を更新する。

## 6. 作業計画

### 6.1 単位

- 方針1：決定はそれを持つフェーズが下す。保持の事実は Binding が公開し、A5 はそれを読むだけにする。A5 が Binding の公開した種類を無視する暫定状態は作らない。
- 方針2：事実を読む側（Storing、OwnSteps）を先に削り、その後に事実を作る側を削る。
- 方針3：各単位は1つの所有コンポーネントと完了条件を持ち、設計・実装の各フェーズは1時間以内に収める（WORKFLOW の Sizing first）。

| 単位 | 領域 | 内容 | 区分 | 受理・記録の動き | 前提 | 見込み |
| --- | --- | --- | --- | --- | --- | --- |
| U0 | Coordinator | オーナー決定の記録（O 番号。Q1〜Q5 と Q3 の補足を含む）、DECISIONS 草案の確定（置き換える項目）、PLAN の G1648 を G1136 に統合 | 文書 | なし | – | 0.5h |
| S1 | Middle 起案、Coordinator 着地 | SPEC 5章の old/new 全文（§5.1 の 5章の行、§4.1 の中核文） | SPEC、独立レビュー | なし | U0 | 1h ＋レビュー |
| S2 | 同上 | SPEC 15章（15.3.5、15.6、15.6.1、15.6.2、15.6.4）の old/new 全文 | 同上 | なし | S1 | 1h ＋レビュー |
| S3 | 同上 | SPEC 3、8、13、22、付録 E、LIBRARY.md、DIAGNOSTICS の old/new 全文、例文のラベル付け直し | 同上 | なし | S2 | 1h ＋レビュー |
| A0 | Back（ライブラリ）、Middle がレビュー | 本体に unsafe の文脈を持つ安全なライブラリ関数の監査（§4.1 の契約義務を基準に。頼る事実がアクセス領域 D（一つの Kotonoha の中）のコードだけが破れるものか、D のすべての呼び出しが文書にした前提を満たすかも見る。`Storage.RefRemainder.init` などの「caller's obligations」と、`DictionaryStorage.Handle` の public な Field に頼る関数を含む） | 監査 | なし | S1 | 1h |
| A1 | Middle（A5）、Front が自分の hunk をレビュー | §7 の I12〜I15（利用者定義の Buffer）を先に加え、以後の単位で回す。格納規則と own-step 警告を削除（`Storing`、`OwnSteps`、`MirTypes.Destruction` の該当メンバー、2 コード、診断アダプター） | Major | 受理・記録（`UnretainedRawStore_Kd` だけで拒否されていたものが受理される） | S1、A0 | 1h |
| B1d | Front（Binding）、Middle がレビュー | 保持の表現変更の設計（`RetentionKind.Chain` と raw 層由来の untie の廃止、rule A の raw 行の廃止）。設計レビュー必須（フェーズをまたぐ表現） | 設計 | なし | S2 | 1h |
| B1a | 同上 | Binding が raw 層の保持行を公開しない：rule A の Value 行と Chain 行、raw 引数の行、転送の raw 絞り込み。**G1648・G1136 はここで解決** | Major | 受理（G1648・G1136 の族、5.7・15.6.4 の例文） | B1d、A1 | 1h |
| B1b | 同上 | raw 層由来の untie を公開しない（`Raw.allocate` などの結果、raw 層への格納） | Major | 受理 | B1a | 1h |
| A2 | Middle（A5） | B1 で空になった事実を読むコードを削除（Chain の閉包、`KeepResult`、`OwnPointer`、`DeclaredUnowned`、`Unowned`、`Cover` の raw 部分） | 振る舞い不変 | なし（スナップショットで確認） | B1b | 1h |
| A3a | Middle（A5） | raw の Ref と `Storage` はアドレスを作らない（`Addresses` を削除。`RawSlice` の裏付けは残す）、exposed 保持者と Φ_N を削除 | Major | 受理 | A2 | 1h |
| A3b | Middle（A5、MIR の型の事実） | `MirTypes.HoldsLoans` が raw 層を Loan の運び手と数えない（所有層の中身は BU-91 のまま）、raw の参照外しで読んだ値は何も運ばない（Q1 (a)）、anchored Loan は自分だけを運ぶ | Major | 受理 | A3a | 1h |
| A4 | Middle（A5） | pun 規則を削除（`Puns`、`PunKeys`、`PunTypes`、Δ・Φ_M と tier） | Major | 受理・記録（`Unsupported_Kd` の制限が消える） | A1、A3b | 1h |
| B2 | Front（Binding） | `TyCtxt.Raw` の `RawStep`・`RawMembers`・`StoredStep`、pun 用の Place の事実、`Binding.Holdings` の raw 部分を削除（`SelfAdmitted` は残す） | 振る舞い不変 | なし | A3b、A4 | 1h |
| L1 | Back（ライブラリ） | raw 層の `during source/target/static` 20 行と `static` の claim 1 か所を通常の `raw/T` に | 振る舞い不変 | なし | A4 | 0.5h |
| C1a | Front（Binding） | 所有層への書き込み規則を Q2 (d) に：unsafe の文脈の中の `null` リテラル以外の書き込みを受理し、外では unsafe の文脈のエラーにする。排他借用はエラーのまま。claim はまだ受理する | Major | 受理・記録（claim なしの unsafe の書き込みが受理、unsafe の外の書き込みの記録が Origin 関係エラーから unsafe の文脈のエラーに） | R7 終了 | 1h |
| L2 | Back（ライブラリ） | `self` の claim 1 か所（Formatting.kimi:396）を外す（すでに unsafe の中）。削った規則を根拠に挙げるコメント3か所（Formatting.kimi:410-411 の条件3、Array.kimi:497-498 と Storage.kimi:126-128 の「current holder」）を、所有の約束を根拠に書き直す（`intoString` の Take は、ポインタの写しでは層と `string` が二重に所有するため要る） | 振る舞い不変 | なし | C1a | 0.5h |
| C1b | Front（Syntax・Binding） | raw 層の `during` を inline storage の `self` だけにし、ほかと claim（`self` の claim を含む）を Language エラーにする（`RawClaim`、`Conversions.Raw` の claim 部分）。テストの入力の claim を unsafe の書き込みに変える | Major | 記録（`raw/T during o` と claim が Language エラーに） | L1、L2 | 1h |
| C1c | Front（Binding） | `RawOrigins.*` を所有の印だけに縮約（`SelfAdmitted` は残す）、`PlaceAuthority.Raw`、`MirSteps`・`MirOrigins` の raw の step 分類 | 振る舞い不変 | なし | C1b | 1h |
| U10 | Coordinator | STATUS、PLAN（行の精査と閉鎖）、CODEMAP、DIAGNOSTICS、COMPILER_ARCHITECTURE | 文書 | なし | 各単位 | 1h |

合計の見込みは約 18〜20 時間。テストの変更を含み、検証の待ち時間とレビューの往復は含まない。どの単位も、開始時の見積もりで1時間を超えそうなら、さらに分割する。

### 6.2 順序と着地

**SPEC と実装の対応**
- S1〜S3 は全体を起案して独立レビューを通し、オーナー承認を得る。
- 着地は、それぞれを実装する単位と同じウィンドウにする。SPEC と実装の乖離を長く残さないため。
  - 5.2.1 の格納規則と own-step の段落 → A1
  - 5.2.1・5.7・15.6.4 の保持の文 → B1a・B1b
  - 15.6 の Addresses・raw 到達・pun → A3・A4
  - 5章冒頭の unsafe の列と 5.7 の Writing a Field → C1a
  - 5.7 の Origin 表と claim、3.3.2、13 → C1b
- 乖離が避けられない期間は、STATUS に境界として記録する。仕様を実装に合わせて狭めることはしない（AGENTS）。

**ウィンドウ**
- A1、B1a、B1b、A3a、A3b、A4、C1a、C1b はどれも受理か記録を動かす。
- 同じ領域の受理を動かす単位は、1ウィンドウに1つ（DECISIONS Q18）。
- B1 は Front、A は Middle なので、ファイルが重ならなければ同じウィンドウに1つずつ入れられる。

**振る舞い不変の単位**
- A2・B2・L1・L2・C1c は、前提の単位が着地した後なら振る舞い不変。スナップショットに差分がないことで示す（VERIFICATION の behavior-preserving commits）。

**R7 の保留**（PLAN §3 項目4、R7 plan rev 69 (B)）
- R7 の終了までは、不健全な受理・誤ったコード・R7 単位の妨げ以外は、オーナーが裁定した単位だけが進める。
- G1648 は誤った拒否で、PLAN の行によれば G1615 の B2 行（R7-M13）にかかわる。
- Q4 (a) により、S1・S2・A0・A1・B1・A2〜A4 はオーナー裁定として R7 中に進める。G1648 は B1 の着地時に受理される。
- S3・B2・L1・L2・C1 は R7 の終了後。
- Binding を触る B1 は、R7 の Binding 単位とファイルが重ならないことを、着手時に `git merge-tree` で確認する。
- C1 は記法改訂を待たず、記法改訂より先に着地させる（§4.4）。

## 7. カバレッジ表

- 基準の結果は dev `183128e84` の CLI で確認したもの。
- 単位のテスト行は、所有クラス（`MirBorrowsTest`、`RawStorageTest` など）に置く。
- SPEC 改訂後のラベルは S1〜S3 で付け直す。

**V（C案で有効、今は拒否）**

| 行 | プログラム | 基準 | 受理される単位 |
| --- | --- | --- | --- |
| V1 | G1648 本体（§3.1） | 2:5 | B1a〜B1b |
| V2 | G1648 の Closure 内の双子 | 3:9 | B1a〜B1b |
| V3 | G1136 p06、fl_plain（O-453 の `reset`） | 6:5、10:5 | B1a〜B1b |
| V4 | ループ後の `usep(zs[0])`、`zs[0] = null` | 3件ずつ | B1a〜B1b |
| V5 | null 要素で `next` 1回の後に読む（n1）、null 要素のループの後に読む（n3） | 拒否 | B1a〜B1b |
| V6 | 固定長配列、struct 内の Array、タプル要素、入れ子 Array、`Dictionary<i32, raw/u64>` | 拒否 | B1a〜B1b |
| V7 | v05 `Array<raw/(ref/i32)>`、v06 `Array<P>`（`P.p: raw/u8`） | 2:5、6:5 | B1a〜B1b |
| V8 | v01（パラメータ `p: uniq/Array<raw/u64>` の参照先を回し、後で読む） | 6:5、6:10 | B1a〜B1b |
| V9 | R3 の reset2（`let r = b@uniq` を経由して `b.arr` を回し、後で `b` を読む） | 8:5、11:5 | B1a〜B1b |
| V10 | `step<E>(it@uniq)` の v05・v06 版 | 拒否 | B1a〜B1b |
| V11 | `Kimi.Iteration.borrowing(it@uniq)` の反復 | 2:5、3:5 | B1 で確認。残れば原因を別に分析する |

**F（C案で有効になるが、unsafe の行は未定義動作になりうる）**

| 行 | プログラム | 基準 | 受理される単位 |
| --- | --- | --- | --- |
| F1 | 穴の例（§4.3） | 5:5 | A3a |
| F2 | i01（本体が `w@follow@raw` を要素に格納し、`y = 5` の後に `zs` を使う） | 6:5、9:5、10:5、10:10 | A3a |
| F3 | SPEC の例文：5.2.2 anchored・anchoredPart、5.7 fill・fillFrom・pairs・throughField、15.6 punnedRef、15.6.4 oneLayer・twoLayers・Writer・later・laterAlloc・chain。例文は書き換える | エラー | B1・A3・A4 |
| F4 | 格納規則のテスト（`MirBorrowsTest.Storing`）と own-step のテスト（`.OwnSteps`）の行 | `UnretainedRawStore_Kd`、`OwnStepDeparture_Kd` | A1 |
| F5 | pun の `Unsupported_Kd` の行（STATUS が挙げる gCSecondStrideBad、gCPaddingOk、rTupleOverBad、rTupleCallBad、vMixedStatedBad、pZeroBesidePtrBad、fieldPunBad、tuplePunnedBad、tupleCopiedPunBad）と、Storing の `OwnershipDepthLimit_Kd` の行 | `Unsupported_Kd`、`OwnershipDepthLimit_Kd` | A1・A4 |
| F6 | 15.6 の Holders の境界：raw ポインタだけを持つ型の値は Loan を運ばない（例：`(raw/u8, i32)` のタプルに `y@ref` 由来のポインタを入れた後に `y` を書く） | エラー | A3b |
| F7 | 中で raw ポインタを捕捉する Closure、static に格納した raw ポインタ | 既存テスト | A3 |
| F8 | `MirBorrowsTest.Raw` の `ADuringSelfLayerReachesItsHolder` の `direct`・`throughRef`（所有層から読んだポインタ `p` で `unsafe => e = p[0]`、`y = 5` の後に `e` を使う）。同じテストの `live` は I12 と同じくエラーのまま | `y = 5` | A3b |
| F9 | Q1 の例（§10）：raw から読んだ `uniq/(ref/i32)` に `y@ref` を格納した後の `y = 2` | 拒否 | A3b |

**I（C案でも無効のまま。安全なコードの保証）**

| 行 | プログラム | 基準 | 期待 |
| --- | --- | --- | --- |
| I1 | 反復中に `zs.append(3)`（`Array<i32>`） | 4:9 | 変わらない |
| I2 | `var it = zs.iterateUniq()`、`zs.append(2)`、`it.next()` | 4:5 | 変わらない |
| I3 | `next` の項目を残したまま `zs.append(2)`、その後に項目を使う | 7:5 | 変わらない |
| I4 | `Array<ref/i32>` に `a@ref` を入れて `a = 2`、その後に使う | 5:5 | 変わらない |
| I5 | G1648 の形を `Array<ref/i32>` で回し、項目に `y@ref` を書いた後に `y = 3`、その後に `zs` を使う | 9:5（ほかに 10:5、10:10） | 9:5 は残る。10:x は単位で記録を選ぶ |
| I6 | `Dictionary<i32, ref/i32>` に `y@ref` を入れ、`y = 3` の後に所有反復で使う（`during self` の中身、BU-91） | 6:5 | 変わらない |
| I7 | `Array<ref/i32>` に `y@ref` を入れ、`y = 3` の後に所有反復で使う | 6:5 | 変わらない |
| I8 | `let s = y[1..]` の後に `y[0] = 5`、その後に `s` を使う（`RawSlice` の裏付け） | 4:5 | 変わらない |
| I9 | Q2 (d)：unsafe の外で所有層に `null` リテラル以外を書く（型の外の `var` Field、型の constructor の中の claim なしの書き込み） | 既存（R4-M110 のテスト）。Origin 関係エラー | C1a からは unsafe の文脈のエラー。unsafe の中なら受理 |
| I10 | Q2 (d)：所有層の Place の排他借用（`b.data@uniq`、`exchange(b.pair@uniq, …)`） | 既存。エラー | 変わらない（unsafe の中でもエラー） |
| I11 | 移行期間の形：`raw/T during o`、`raw/T during static`、メソッドの署名と本体の `raw/T during self`（受け手の Origin。5.7 Origins、15.2.1）、claim `E@(raw/U during …)` | 受理（claim は unsafe の中で）。メソッドの形は未計測 | C1b までは受理、その後は Language エラー |
| I11b | 自由関数の署名、型引数の中、pointee の層の `raw/T during self` | 既存。エラー（`SpecializationBindingTest` の G888 R18 は `MissingOriginBinding_Kd`、`RawPointerSyntaxTest.ARawOriginIsOneAtomOfABorrow` は `InvalidOriginBinding_Kd`） | 変わらない（C1b で記録の種類を確認する） |
| I12 | 利用者定義の `Buffer<ref/i32>`（SPEC 5.6）に `x@ref` を push、`x = 2` の後に `inspect(b.get(index: 0))` | 未計測（A1 で追加時に確認） | `x = 2` がエラー |
| I13 | I12 の形で push の後に `let c = b@move`、`x = 2` の後に `inspect(c.get(index: 0))` | 未計測 | `x = 2` がエラー（Loan が移動先についていく） |
| I14 | `Buffer<raw/i32>` に `x@raw` を push、`x = 2` の後に格納したポインタを `x@raw` と比較する | 未計測 | 受理（所有層の保持者が raw 要素の指し先まで借用しない） |
| I15 | `get`・`items`・`view().get` の結果を残したまま `b.push(…)`、その後に結果を使う。最後の使用の後の `push` | 未計測 | 前者はエラー、後者は受理（3組とも） |
| I16 | ライブラリの形：group 関数から `unsafe => (*handle).data = memory` | 既存。受理 | 変わらない |
| I17 | unsafe の外の変位（`let q = p + 1`） | 既存。エラー | 変わらない |

注：I3・I4・I5 のプローブには本題と無関係な記録（名前の解決など）も出ていた。テスト行にするときに書き直す。

注：第2レビューが挙げた「破棄を観測できる Non-Copy 要素を入れた Buffer を Move して破棄し、各要素を逆順に1回だけ破棄し、allocation を1回解放する」はコード生成の振る舞いで、C案はコード生成を変えないので対象外。C1b で Buffer の claim を外した後は、`RawStorageTest` の既存の Buffer の native 行（`RawOriginLegacyBuffer` など）を回す。

## 8. 検証

- 各単位：対象クラスの Unit 検証（`scripts/verify.ps1 -Class XunitTest.…`）。ライブラリを変えるときは `KimiLibraryShapeTest` も。
- 診断スナップショット：単位ごとに予想される受理・記録の移動を列挙し、それ以外の差分がないこと。
- ウィンドウ：Session（スイート全体、マイルストーン、意味スナップショット）。コード生成は変わらないが、L1 でライブラリが変わるのでネイティブ fixture も一度回す。
- 性能：A5 の Work とアロケーション（`MirBorrowsTest` の scaling 行）、コンパイラーのパイプラインのベンチマーク。削減を数値で示す。
- レビュー：安全なコードだけで未定義動作に至るプログラムを作れないか、敵対的に探す（§4.3 の境界の検証）。

## 9. リスクと対策

| リスク | 対策 |
| --- | --- |
| 安全な API が、気づかないところで raw の追跡に頼っている | §4.3 の確認済み事実、A0 のライブラリ監査（最初の受理移動より前）、I 行で安全なコードの保証を固定 |
| 利用者の既存 API が健全でなくなる（§4.3 の例） | SPEC と STATUS に契約義務を明記する。`during self` と `Loan<>` での表し方を例で示す |
| raw の参照外しで読んだ値の扱い | Q1 (a) で決定（何も運ばない）。値の型が貸し手を守らないことを SPEC に一文で書く（§4.1） |
| 利用者定義の所有型（SPEC 5.6 の Buffer の形）の保証が、管理型の I 行では検査されない | I12〜I15 を A1 で先に加える |
| 実装者が「BU-91 を残した」ことで所有層の検証を済ませてしまう | BU-91 は fit だけで、位置の判定は `SelfAdmitted`（R4-M154 の Q2 (a)）。C1c と B2 の完了条件に `SelfAdmitted` を残すことを入れる |
| テストの変更量が大きい（180 ファイル） | 単位ごとに対象クラスを絞り、見込みに含める |
| R7 の Binding 単位とファイルが衝突する | B1 の着手時に `git merge-tree` で確認。B2・C1 は R7 後 |
| 記法改訂と二重作業になる | C1 を記法改訂より先に着地させ、記法草案の raw 部分を C案に合わせて削る |
| SPEC と実装が長くずれる | S の各部を実装単位と同じウィンドウで着地させ、避けられない期間は STATUS に記録 |
| private・internal な関数（所有を引き受ける constructor など）の前提や、領域 D だけが書ける Field の値を、D の別の安全なコードが破る | 契約の境界を一つの Kotonoha の中のアクセス領域 D と SPEC に書き（§4.1、5章冒頭の例外）、§4.3 に例。ライブラリは A0 で監査 |
| unsafe の利用者がコンパイル時の助けを失う | 方針どおり（オーナー決定）。SPEC と STATUS に境界を明記 |

## 10. 決定事項（オーナー判断）

すべて 2026-12-02 に決定した（原文：「推奨案でOKです。」「また、他の推奨提案も全て採用します。」）。各問いの例と選択肢は、判断の記録として残す。

### Q1 raw の参照外しで読んだ値は何を運ぶか

**決定：(a)**。値の型が貸し手を守らないことを SPEC に一文で書く（§4.1、第2レビュー③）。

```kimi
func keep(slot: uniq/(ref/i32), v: ref/i32) => ()

func h(p: raw/(uniq/(ref/i32)))
    var y: i32 = 1
    let s: uniq/(ref/i32) = unsafe => *p   // raw から読んだ参照
    keep(s, y@ref)                         // s の先に y の参照を格納しうる
    y = 2
```

| 選択肢 | `y = 2` | 実装 |
| --- | --- | --- |
| **(a) 何も運ばない（決定）** | 受理（`*p` の先を後で使うと未定義動作になりうる。作者の責任） | 最も単純。E への経路が不要 |
| (b) 本体外のストレージを指しうる値（Φ_E・Φ_W）として扱う | エラー（E が y の Loan を保持し続ける） | E への経路（前回の原因 C2）が残る |

### Q2 所有層（`self` 層）への書き込み規則

**決定：(d)**。第2レビュー①を受けて推奨を (a) から (d) に改めた。(a) は所有の引き受けを印なしで書けるようにし（今の SPEC は claim を要求するので後退になる）、文案どおりならライブラリの group 関数からの書き込みを拒否する。

```kimi
struct Buf
    var data: raw/u8 during self
    public init() => self.data = Raw.allocate<u8>(16)
    init(adopt: raw/u8) => self.data = adopt      // 呼び出し元のポインタの引き受け
    public func grow(self: uniq/Self)
        let memory = Raw.allocate<u8>(32)
        unsafe => Raw.release(self.data)
        self.data = memory                  // 今は claim が要る（memory@(raw/u8 during self)）
    drop => unsafe => Raw.release(self.data)

func f(other: raw/u8)
    var b = Buf.init()
    b.data = other                          // 型の外からの書き込み（Field が見えれば書ける）

func lib(handle: raw/Buf, memory: raw/u8)
    unsafe => (*handle).data = memory       // ライブラリの形（DictionaryStorage.kimi:176 など）
```

| 選択肢 | `init()`・`grow` | `init(adopt:)` | `f` の `b.data = other` | `lib` |
| --- | --- | --- | --- | --- |
| (a) 型の外では null だけ、型の本体の中では任意の raw ポインタが合う | claim なしで書ける | 印なしで受理（`drop` が他人の領域を解放しうる） | Origin 関係エラー | 文案どおりならエラー（型の外） |
| (b) 規則を廃止し、どこでも任意の raw ポインタが合う | claim なしで書ける | 印なしで受理 | 受理。`b` の `drop` が他人のストレージを解放する | 受理 |
| (c) 今のまま（claim を `self` に限って残す） | claim が要る | claim が要る | エラー | 受理 |
| **(d) `null` リテラル以外の書き込みは unsafe の文脈が要る。排他借用はエラー。型の内外を区別しない（決定）** | `unsafe =>` が要る | `unsafe =>` が要る。任意のポインタを引き受ける API は private か internal な constructor と public な unsafe 関数の組（§4.3） | unsafe の文脈のエラー | 受理 |

(d) では claim がなくなり、raw の適応の例外も消える（Q5）。書き込みの約束は所有の約束で、破棄時だけでなく、層を次に書き換えるか取り出すまで、または保持値が終わるまで続く。アクセス経路は制限せず、各アクセスは 5.2.1 の条件、解放は `Raw.release` の条件に従う（第3レビュー 1 とその再レビュー B1、§12.3、§12.4）。他人の所有する記憶域を所有層に書いた場合、get や push がそこを触って起きる未定義動作は、書き込んだコードの約束違反として説明できる（§4.1）。

### Q3 own-step 警告（`OwnStepDeparture_Kd`）を残すか

**決定：(a)**。

```kimi
var b = Buf.init()
let p = b.data          // 所有ステップを通したポインタ
let moved = b@move      // b の移動で p は無効になりうる（今は Warning）
unsafe => *p = 1
```

| 選択肢 | 結果 | 実装 |
| --- | --- | --- |
| **(a) 削除（決定）** | Warning なし（作者の責任） | A5 の `OwnSteps` とアドレス追跡を消せる |
| (b) 残す | Warning が出る | own-step のアドレス追跡（A5）を残す必要があり、C案の削除と矛盾する |

**補足（2026-12-02、再レビュー S3。オーナーが決定、原文「削ってください」）**：Warning だけでなく、own step を通したポインタの authority の制限（SPEC 5.2.1 条件3の3つ目「a Move of that value ends it」）も削る。
- 制限の理由は、own step で読んだポインタが、読んだときの保持者に届くことだった（Loan の追跡のため）。C案ではこの理由がなくなる。
- 所有の約束はアクセス経路を制限しない（§4.1）。
- 削るのは未定義動作の条件だけで、検査もコード生成も変わらない。安全なコードは参照外しをしないので、安全なコードだけで未定義動作に至る経路は増えない。Loan との衝突は条件4、データ競合は §22.3.7 のまま。
- 制限を残すと、理由のない未定義動作の条件と、raw ポインタの own step の規則が SPEC に残る。object payload への own step（15.6.2 のアクセス経路の比較）は、ほかの規則のために残る。

二つの選択肢で結果が分かれる例（値を置いてから使う。置かずに `*p = 1` と書くと、Place がないのでどちらでも未定義動作）：

```kimi
var b = Buf.init()
unsafe => Raw.initialize(b.data, 0)
let p = b.data
let moved = b@move
unsafe => *p = 1        // 制限を残す：未定義動作。削る：moved が記憶域を所有している間は定義された動作
```

- `moved` が解放した後なら、どちらでも条件2（生存）で未定義動作になる。
- 同じ箇条は object payload も対象にしている。削ると、`obj` の payload を指すポインタも、ハンドルの Move の後に使える（条件2と4の範囲で）。

### Q4 R7 の終了前に、どこまで進めるか

**決定：(a)**。S3・B2・L1・L2・C1 は R7 の終了後（§6.2）。

G1648 本体（§3.1）を例にとる。

| 選択肢 | G1648 が受理される時期 | 影響 |
| --- | --- | --- |
| **(a) S1〜S2、A0、A1、B1、A2〜A4 をオーナー裁定として R7 中に進める（決定）** | B1 の着地時 | R7 の Front（Binding）の作業と B1 が並行する。ファイルの重なりを毎回確認する |
| (b) S だけ先に進め、実装は R7 の終了後 | R7 の終了後 | 衝突はない。それまで STATUS の既知の欠陥として残る |

### Q5 raw 層の記法：`raw/T` だけにするか

オーナーの問い（原文）：「記法はraw/Tのみ（raw/T during selfはエラー）、はいかが？」

**決定：所有の印 `raw/T during self` を宣言にだけ残す。** ほかの raw の `during` と claim はすべてエラー。

前提の確認：ライブラリの raw Field のうち所有は3つ（`ArrayRepr.data`、`DictionaryStorage.Handle.buffer`、`HeapBuffer.data`）、非所有は約14（`UniqRemainder.storage` などのビュー。`during source/target/static` の8つの struct は L1 の後に `raw/T`。ほかに `SliceRepr`・`StringRepr`・`BufferRepr`、`Platform.regions`）。SPEC の例の `Cell`、`Plain`、`BufferView` も非所有。

```kimi
public struct Buffer<T>
    let data: raw/T during self       // 決定案：所有の印。(B) では raw/T だけ
    ...

public struct Remainder<T> {source}   // 非所有のビュー（ライブラリの Remainder の形）
    let loan: Loan<uniq/Array<T> during source>
    var at: raw/T

func example()
    var x: i32 = 1
    var b = Buffer<ref/i32>.init(capacity: 1)
    b.push(x@ref)
    x = 2                             // 決定案：エラー。(B)：受理（b は x の Loan を保持しない）
    inspect(b.get(index: 0))          // (B)：未定義動作になりうる
```

| 選択肢 | `Buffer<ref/i32>` | `Remainder.at` | 実装 |
| --- | --- | --- | --- |
| (A) Field の `raw/T` はすべて所有とみなす | エラー（健全） | ビューが持っていない所有を約束し、SPEC の定義上ライブラリのビューがすべて未定義動作。中身の Loan もビューの保持者に帰属し、G1648 と同じ型の誤った拒否が戻る | 不成立 |
| (B) raw は決して所有しない（Rust の `*mut T` と同じ） | 受理。`push` が契約違反になり、Loan を運ぶ T の汎用コンテナが健全に書けない。抜け道は `T is Owned` の制限、保守的な扱いに頼る `[0 of T]` の Field、新しい印の型のどれかで、所有の引き受けにも印がなくなる | 非所有 | 削除は最大（`RawOrigins.*` 全体、5.7 全体、R4-M110、BU-91） |
| **所有の印を宣言にだけ残す（決定）** | エラー（健全） | 非所有 | raw 層に Origin がなくなり、raw の fit・claim・Origin 関係エラーの規則がすべて消える。残るのは所有の印と書き込み規則 (d) |

SPEC では `self` を Origin ではなく「所有する raw 層」として書く。記法改訂後の綴りは `raw{self}/T`。

## 11. 付録

### 付録 A. 現行仕様のまま直す場合の検討（不採用）

- 必要だったもの：
  - O-453 (b) の実装（到達に使った Loan の Place の接頭辞を除外）
  - MirOrigins の Origin 被覆の事実（ある Origin が本体の借用だけを覆うか）
  - E への経路を呼び出し先から見える層に限る規則
  - 転送操作を自身のシグネチャで読む SPEC 改訂（C1）
- 残るもの：v05・v06 は SPEC の文面どおり拒否（`next` を具体化して読む限り）、v01 は A5 の限界として拒否。
- 「アクセス経路の Loan は保持しない」という広い原理（P2）を使い捨てで試すと、G1648・G1136、v05、v06、R3 の reset2 はすべて受理され、SPEC の誤り例は誤りのままだった。ただしこれは raw の追跡を残したまま例外を広げる案で、C案はさらに一段上の簡略化になる。

### 付録 B. 調査に使ったプログラム

worktree の `temp/g1648/` に置いた（Git 管理外）。

- `plain`、`closure`：G1648 本体と Closure 内の双子
- `s/`：V・I 行の一式（G1648、fl_plain、p06、ループ後の読み取り、n3、Dictionary、入れ子、i01、twoLayers、throughField、Writer の drop）
- `q/`：`next` と `step<E>` の比較（`raw/u64`、v05、v06）
- `r/`：R1〜R3 と v01
- `u/`：SPEC の汎用の誤り例 later・laterAlloc・chain
- `z/`：安全なコードの I 行と穴の例
- `t/`：レビューで追加した I 行（I5〜I8）

## 12. レビューの記録

### 12.1 第1レビュー（独立レビュー）

- レビュー：2026-12-01、計画を書いていないエージェントによる1回。判定は REVISE（blocking 2件、should-fix 8件、nit 1件）。
- レビュアーも、安全なコードだけの反例は見つけられなかった。基準の記録（2:5、3:5、5:5）と、主要な数値・ライブラリの事実を確認した。

| 指摘 | 内容 | 反映 |
| --- | --- | --- |
| R1（blocking） | U6〜U8 は振る舞い不変ではない。rule A の Value 行が残る。U4 が Storing の入力（PunKeys）を壊す。U6 は表現変更で Major | §6.1 を組み替えた：Binding が先に raw の保持行を止める（B1、受理移動、設計レビュー付き）。Storing・OwnSteps を先に削除（A1）。A2・B2・L1 だけを振る舞い不変とした |
| R2（blocking） | `self` 層への書き込み方法と BU-91 が未記載 | §4.1 に `self` 層の書き込みの文（Q2 の推奨）と「任意の型の格納内容（BU-91）」を加え、BU-91 を残すと明記。Q2 を例付きで書き直した |
| R3 | 境界の根拠。`MirRvalue.Storage` の raw、`RawSlice` の裏付け、契約義務の欠落、健全でなくなる利用者 API、「Rust 型」の不正確さ | §4.1 に契約義務の文、§4.3 を書き直し（条件付きの境界、例、監査を最初に）、§4.2 に Slice の行、§1 に Rust との違い |
| R4 | SPEC・文書の一覧が不完全 | §5.1 に 5章冒頭、5.3、5.5、5.6、3.1.2、8.1、8.11.2、13、15.3.5、15.6.1、15.6.2、22.6、付録 E、LIBRARY.md、tinyhand を追加。IMPL 21 は変更なし。条件4・5の扱いを §4.2 に |
| R5 | 実装の範囲と数値 | `MirTypes.Holding`、`MirTypes.Destruction`、`MirSteps`・`MirOrigins`、`Binding.Holdings`、ラチェットを追加。`Binding.Retention.*` は 4,779 行。ライブラリは 20 行と claim 2 か所（227 は対象外）。存在しない `TyCtxt.PlaceKey` の記述を修正。§1 の Binding の見込みを §5.2 に合わせた。DECISIONS の候補を追加し、O-453 (b) はコミット参照に。G416 は PLAN に行がないと明記 |
| R6 | R7 の保留、時期、SPEC と実装の乖離、前提 | §6.2 を書き直した（Q4 で時期を決める、S の各部を実装単位と同時に着地）。前提（Q1〜Q4）を §6.1 の表に入れた |
| R7 | 1時間を超える単位 | S を3つ、B1 を3つ、A3 を2つ、C1 を2つに分割。見込みにテストの変更を含めた |
| R8 | A5 が Binding の公開した種類を無視する（所有者の決定の上書き） | 方針1として、Binding が先に公開を止める順序にした（B1 → A2） |
| R9 | カバレッジ表の不足 | I5〜I8 を基準の結果つきで追加（自分でも再現：9:5、6:5、6:5、4:5）。F4〜F7、I9〜I11 を追加 |
| R10 | オーナーへの問いに例がない | Q1〜Q4 を例と選択肢ごとの結果で書き直した。Q5 は AGENTS で決まっているので削除。DECISIONS 草案の Q2・Q3 部分を括弧つきにした |
| R11（nit） | `borrowing` は `uniq/I` の Field、`P@raw` の検査、punning の定義、記法草案の該当節と順序 | §3.4、§4.1、§4.4 に反映 |

### 12.2 第2レビュー（オーナーが提示した外部のレビュー）

- 2026-12-01 にオーナーが提示。指摘4件と Buffer の検証案で、どれも妥当と判定した。精査の中で、指摘外の問題も見つけた（E1〜E4）。
- 反映は 2026-12-02 のオーナー決定による（§2 の 7）。
- 注：今の Q5（記法）は、第1レビューの R10 で削除した旧 Q5 とは別の問いである。

| 指摘 | 内容 | 判定と反映 |
| --- | --- | --- |
| ① | Q2(a) では、所有の引き受け（`self.data = adopt`）を unsafe の印なしで書ける。§4.1 の契約義務は「raw を参照外しする本体」が対象で、adopt の constructor も、`Raw.release` を呼ぶ `drop` もカバーしない。不変条件は破棄時だけでなく、次に Field を使う時点でも要る | 妥当。今の SPEC は claim（unsafe）を要求しているので、(a) は後退になる。Q2 を (d) に改めた（`null` 以外の書き込みは unsafe、排他借用はエラー）。約束はアクセス時点の条件にし、契約義務の対象を「unsafe の文脈を含む本体」に広げた（§4.1）。レビューは型の内外の区別を残す案だったが、E1 のため区別をやめた |
| ② | 「raw の書き込みを追跡しない」と「格納した Loan は所有者が保持する」の境界を明文化する。BU-91 は型の fit だけで、位置の判定は別 | 妥当。§4.1 の中核文は「by a body or by a call」と書いており、文字どおりなら `b.push(x@ref)` で b が何も保持しない（安全なコードで不健全）。本体の中と呼び出しを別の文に分けた（§4.1 Calls）。BU-91 の本文自身が「BU-91 is the fit only」と書いている。BU-91 の一部廃止と `SelfAdmitted` の存続を §4.2、§5.2、DECISIONS 草案に入れた |
| ③ | Q1(a) では、raw から読んだ安全な参照に未検査区間が生じる。`(*p)@ref` と `*p` は意味が違う | 妥当。欠陥ではなく明文化の問題。値の型が貸し手を守らないことを §4.1 に一文で入れた。範囲の確認として、既存テストの2行が受理に移ることを F8 に入れた（E3） |
| ④ | 計画 §4.2 は変位を安全な操作としているが、今の SPEC では `p + n` に unsafe が要る | 妥当。計画の誤り。§4.2 と §4.1 を直した。誤りの出どころは、おそらく SPEC 5.7 Typed paths の「None of these needs an unsafe context」（Origin の保持に claim が要らないという意味）。§5.3 では変位自体に未定義動作の条件があるので、unsafe のまま |
| Buffer の検証 | 管理型の I 行では、利用者定義の `raw/T during self` の経路を検査しない。5行の検証案 | 1〜4 を I12〜I15 として A1 で先に加える。5（破棄順と解放1回）はコード生成の振る舞いで、C案の対象外（§7 の注） |

| 指摘外 | 内容 | 反映 |
| --- | --- | --- |
| E1 | Q2(a) の「型の本体の外では null だけ」は、ライブラリの書き込み（`DictionaryStorage.kimi:176,254`、`Storage.kimi:458,470,518`。group 関数から raw の Place を通して書く）を拒否する。今の SPEC は「参照外しを通らないパス」だけを制限しているが、文案はこの限定を落としていた | Q2 (d) で型の内外の区別をやめた。I16 を加えた |
| E2 | `unsafe` は `func` の前にしか書けず、constructor は unsafe にできない | 任意のポインタを引き受ける API は、private な constructor と public な unsafe 関数の組で書く（§4.1、§4.3） |
| E3 | `MirBorrowsTest.Raw` の `ADuringSelfLayerReachesItsHolder` の `direct`・`throughRef` は、Q1(a) で受理に移る。所有者自身の本体でも、所有層から読んだポインタは中身の Loan を失う | F8 に加えた |
| E4 | `raw/T during o` をエラーにするなら、適応の外側の raw の例外（記法草案の `q@raw{r}/U`）も消える | §4.4 に反映。Q5（記法）で、所有の印を宣言にだけ残すことを決めた |

### 12.3 第3レビュー（オーナーが提示した外部のレビュー）

- 2026-12-02 にオーナーが提示。SPEC の着地前に直したい2点と、細かな訂正1点。どれも妥当と判定し、SPEC（7.6、9.4.1、5.6 の `release`、5.7 の Origins）と照合して反映した。
- 第2レビュー①の反映（約束をアクセス時点の条件にした）のうち、「アクセス経路の独占」の部分をこのレビューで置き換えた。
- 下の表は最初の反映を記録したもの。1 の約束の範囲と終わり、2 の境界（`Body(C)`）、3 の I11b の範囲は、再レビューで直した（§12.4）。

| 指摘 | 内容 | 判定と反映 |
| --- | --- | --- |
| 1 | §4.1 の書き込みの約束（次に書き換えるまで、この層かそこから派生したポインタだけがアクセスする）は、所有とアクセス経路を混ぜている。`self.data = p` の後の `Raw.initialize(p, 42)` は、文字どおりには未定義動作になる。逆に、局所変数を指すポインタのアクセスを Field 経由にそろえても、`Raw.release` の権限は得られない | 妥当。約束を所有の約束にした：書く側が渡せる所有権を持ち、次に書き換えるまでほかに所有者がいない（解放や中身の終了・取り出しは保持値への操作の中だけ）。アクセスは経路を問わず 5.2.1 の条件、解放は `Raw.release` の条件に従う（§4.1）。二つの初期化の例と局所変数の例を §4.3 に入れた。格納前の別名を無効にする強い制約は採らない |
| 2 | 「安全なコードが与えうるすべての入力で契約を守る」を private な `init(pointer:)` に単独で当てはめると衝突する（同じ型の別の安全な関数から任意のポインタで呼べる）。`unsafe func` は本体を unsafe の文脈にしない（7.6） | 妥当。新しい構文は足さず、private な関数は文書にした前提に頼ってよく、その前提は `Body(C)`（9.4.1）の呼び出しがすべて満たす、と書いた（§4.1）。境界を private に限るのは、前提を満たす責任を型の実装にとどめるため。§4.3 の例に private な `init` の safety 文書と、`adopt` の呼び出しに unsafe が要らない理由を加えた。A0 の監査項目と §9 のリスクにも入れた |
| 細 | I11 の基準欄が、パラメータの `raw/T during self` を「受理」としている。今の 5.7 でも `self` は struct・enum の inline storage だけ | 妥当（5.7 Origins の「`self` names the holding value only on a raw layer in the inline storage …」）。I11 から外して I11b（今もエラー、変わらない）を加え、§1 と §4.2 の書き方も直した |

### 12.4 第3レビューの反映への独立レビュー

- 2026-12-02、反映を書いていないエージェント（Opus 5.5）による1回。判定は REVISE（blocking 2件、should-fix 4件、nit 2件）。
- レビュアーは、`OwnedCell` の二つの初期化が定義された動作になること、局所変数の引き受けが約束違反になること、`adopt` に unsafe が要らないこと、§4.3 のコードが SPEC に合うことを確認した。合うことの根拠は次の4つ：constructor に `unsafe` は付けられない、`let` Field を Unsafe Block の中で初期化できる、`Raw.initialize` は位置引数、private が既定。
- 指摘はすべて、SPEC とライブラリで確かめてから反映した。

| 指摘 | 内容 | 反映 |
| --- | --- | --- |
| B1（blocking） | 所有の約束の「保持値への操作の中だけ」について、3つの問題を指摘：<br>・広すぎる：`b@ref` を受け取った関数が `Raw.release(b.data)` を呼べ、`drop` の二重解放の責任が `drop` 側に来る。<br>・狭すぎる：保持値が貸した `uniq` を通した安全な書き込みや、保持値を含む値を受け取る `takeFirst` を含まない。<br>・終わりが曖昧：`intoString` は層を取り出して allocation を `string` に渡すが、層を書き換えない。保持値の Move での「その Place」もはっきりしない。<br>あわせて、「ポインタの指す記憶域」は provenance と書くべき | §4.1 を書き直した。所有の対象は provenance の記憶域。所有は、層が書き換えられるか取り出されるか、保持値が終わるまで続く。保持値のために動くコードは、保持値、その借用か保持値を含む値の借用、それらへのポインタを受け取ったコードで、そのコードが貸した参照を通す場合も含む。`drop` 以外で解放するコードは、保持値を次に使う前に層を書き換える。§4.3 にライブラリの形と違反の例を加え、§5.4 と §10 Q2 も合わせた |
| B2（blocking） | 境界を private・`Body(C)` にすると、次の3つと衝突する：<br>・SPEC 5.6 の Buffer の `internal var length`<br>・ライブラリの `internal init` の「caller's obligations」（`Storage.RefRemainder` など）と `Handle` の public な Field<br>・SPEC 5章冒頭の「Safe code alone never causes undefined behavior」 | レビューの (a) を採った。頼ってよい事実を「一つの Kotonoha の中のアクセス領域 D のコードだけが破れる事実」とした。D の関数が文書にした前提と、D だけが書ける Field の値が当たり、D のコードがそれを守る。外部レビューの「公開された安全な入口から到達できる実行」と同じ考え方。5章冒頭の文に D の例外を加える行を §4.2 と §5.1 に入れた |
| S1 | private な関数も関数値にできる（7.7.4）。private な root 宣言の領域は `Kotonoha(K)`（9.4.1） | D の文に「D で作った関数値を通した呼び出しも D が守る」を入れた。D を一般化したので、root 宣言の場合も含まれる |
| S2 | メソッドの署名と本体では `self` は受け手の Origin（15.2.1、5.7 Origins）なので、メソッドの `raw/T during self` は今は `during o` として受理される。今もエラーなのは、自由関数の署名、型引数の中、pointee の層 | 妥当。外部レビューの訂正も、この点では不正確だった。I11 にメソッドの形を入れ（未計測）、I11b を自由関数の署名・型引数・pointee の層に絞った。根拠はテストの記録。§1 と §4.2 も直した |
| S3 | 「アクセス経路を制限しない」と、5.2.1 条件3の Origin の制限・own step の authority の制限が未整理 | 条件3の制限のうち、Origin の部分と own step の部分を削ると §4.2 と §5.1 に書いた。own step の部分は Q3 の例の意味を変えるので、§10 Q3 の補足としてオーナーに確認し、削ることに決まった（§2 の 10） |
| S4 | §4.3 の `Cell` は、SPEC 5.7 の非所有の `Cell` と同じ名前 | `OwnedCell` に変えた |
| N1 | 「a value other than `null`」は実行時の性質 | 「a source other than a `null` literal」にした（§4.1、§5.4、§1） |
| N2 | 契約義務の対象に constructor・`drop`・Closure がない。unsafe 関数の義務が書かれていない | 「A function, constructor, accessor, `drop` or Closure」と「(an unsafe function: for every input that meets its safety contract)」を入れた。A0 の監査項目も D に合わせた |

**確認ラウンド**（同じレビュアー）：判定は APPROVE。blocking の残りはない。残った should-fix 3件と nit 2件は、どれも反映した。
- S1：D の文に「安全なコードが D の中からしか破れない事実」と「Field への書き込み」を入れた。unsafe なコードならどこからでも破れるので、元の文のままでは例外が空になっていた。§1 と §5.4 にも同じ変更を入れた。
- S2：§10 Q3 の補足の例に `Raw.initialize` を加え、二つの選択肢で結果が分かれるようにした。object payload も対象になることを書き、「own step の概念が残る」を「raw ポインタの own step の規則が残る」に直した。
- S3：削った規則を根拠に挙げるライブラリのコメント3か所の書き直しを、L2 に加えた。
- N1：constructor は「private か internal」にした（§4.3、§10 Q2）。§12.3 の注に点 1 も直したことを入れた。§5.4 の own step の削除は、オーナー確認待ちと明記した。Rejected に、アクセス経路を制限する約束と `Body(C)` の境界を加えた。
- N2：条件3の1つ目から「fits that drop the Origin」も削ることにした（§4.2）。
