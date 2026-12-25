"""產生營業稅測試申報檔（假資料，只供本機檢核，不可上傳）。依作業要點附件五（81 碼）與附件六（112 欄）。"""
import os, sys
from decimal import Decimal, ROUND_HALF_UP
def r(x): return int(Decimal(x).quantize(Decimal(1), ROUND_HALF_UP))
def ban_ok(b):
    t=0
    for d,w in zip(b,(1,2,1,2,1,2,4,1)):
        p=int(d)*w; t+=p//10+p%10
    return t%5==0 or (b[6]=='7' and (t+1)%5==0)
def fake(start):
    n=start
    while not ban_ok(f'{n:08d}'): n+=1
    return f'{n:08d}'
BAN='12345675'; assert ban_ok(BAN)
TAXNO=sys.argv[2] if len(sys.argv)>2 else '420127777'
YM='11510'
B1,B2,S1,S2,S3=[fake(x) for x in (10000000,10000100,10000200,10000300,10000400)]
# fmt, 年月, 買方, 賣方, 字軌號碼, 銷售額, 課稅別, 稅額, 扣抵
rows=[
 ('35','11509',B1,BAN,'EJ10000001',100000,'1',5000,' '),
 ('35','11510',B2,BAN,'EJ10000002',250000,'1',12500,' '),
 ('35','11510',' '*8,BAN,'EJ10000003',2100,'1',0,' '),      # 個人客戶：含稅總額，稅額填 0
 ('35','11510',' '*8,BAN,'EJ10000004',0,'F',0,' '),          # 作廢
 ('33','11510',B1,BAN,'EJ10000001',10000,'1',500,' '),       # 折讓
 ('25','11509',BAN,S1,'EK20000001',20000,'1',1000,'1'),      # 可扣抵費用
 ('25','11510',BAN,S2,'EL30000001',60000,'1',3000,'2'),      # 可扣抵固定資產
 ('25','11510',BAN,S3,'EM40000001',3000,'1',150,'3'),        # 不可扣抵（例如交際費）
]
def txt(rows):
    out=[]
    for i,(f,ym,buy,sell,inv,amt,tt,tax,ded) in enumerate(rows,1):
        l=f'{f}{TAXNO}{i:07d}{ym}{buy}{sell}{inv}{amt:012d}{tt}{tax:010d}{ded}{" "*5} {" "}{" "}'
        assert len(l)==81,(len(l),l); out.append(l)
    return ('\r\n'.join(out)+'\r\n').encode('ascii')
def calc(rows,carry=0):
    c={}
    s35=[x for x in rows if x[0]=='35' and x[6]=='1']
    b2b=[x for x in s35 if x[2].strip()]; b2c=[x for x in s35 if not x[2].strip()]
    g=sum(x[5]+x[7] for x in b2c); net=r(Decimal(g)/Decimal('1.05'))
    c[5]=sum(x[5] for x in b2b)+net; c[6]=sum(x[7] for x in b2b)+g-net
    s33=[x for x in rows if x[0]=='33' and x[6]=='1']
    c[17]=sum(x[5] for x in s33); c[18]=sum(x[7] for x in s33)
    c[21]=c[5]-c[17]; c[22]=c[6]-c[18]; c[25]=c[21]
    p=lambda d:[x for x in rows if x[0]=='25' and x[8]==d]
    c[32]=sum(x[5] for x in p('1')); c[33]=sum(x[7] for x in p('1'))
    c[34]=sum(x[5] for x in p('2')); c[35]=sum(x[7] for x in p('2'))
    c[44],c[45],c[46],c[47]=c[32],c[33],c[34],c[35]
    c[48]=c[44]+sum(x[5]+x[7] for x in p('3')); c[49]=c[46]+sum(x[5]+x[7] for x in p('4'))
    c[101]=c[22]; c[107]=c[45]+c[47]; c[108]=carry; c[110]=c[107]+c[108]  # 401 的 106 欄必須為 0（BLR 步驟三實測）
    d=c[101]-c[110]; c[111]=max(d,0); c[112]=max(-d,0); c[113]=c[47]; c[114]=min(c[112],c[113]); c[115]=c[112]-c[114]
    return c
def s9(v,n):
    s=f'{abs(v):0{n}d}'; assert len(s)==n
    return s[:-1]+('{ABCDEFGHI' if v>=0 else '}JKLMNOPQR')[int(s[-1])]
# 附件六：欄序 -> (申報書代號, 長度)
M={}
def m(seq,codes,n):
    for i,k in enumerate(codes): M[seq+i]=(k,n)
m(9,[1,5,9,13,17,21],12); m(15,[2,6,10,14,18,22],10); m(21,[82],12); m(22,[7,15,19,23],12); m(26,[4,8,12,16,20,24],12)
for i,k in enumerate(range(52,62)): M[32+i]=(k,12 if k%2==0 else 10)
M.update({42:(62,12),43:(63,12),44:(64,10),45:(65,12),46:(66,10)}); m(47,[25,26,27],12); m(50,[28,30,32,34,36,38,40,42,44,46],12)
m(60,[29,31,33,35,37,39,41,43,45,47],10); m(70,[48,49],12); M[73]=(51,10); m(74,[78,80,73,74],12); m(78,[79,81,75,76],10)
m(82,[101,103,104,105,106,107,108,109,110,111,112,113,114,115],10); m(105,[67,69,71],12); m(108,[68,70,72],10); M[111]=(84,12); M[112]=(85,10)
def tet(c,cnt):
    f=[None]*113
    f[1],f[2],f[3],f[4],f[5],f[6],f[7],f[8]='1','0'*8,BAN,YM,'1',TAXNO,'0',f'{cnt:010d}'
    for q,(k,n) in M.items(): f[q]=s9(c.get(k,0),n)
    f[72]='000'; f[96],f[97],f[98],f[99],f[100],f[101],f[102],f[103],f[104]='1','H','1','','測試','02','12345678','',''
    assert all(x is not None for x in f[1:]),[i for i,x in enumerate(f) if x is None][1:]
    l='|'.join(f[1:]); assert l.count('|')==111
    return (l+'\r\n').encode('utf-8')
def cnt(rw): return sum(1 for x in rw if x[0] in('31','32','35') and x[6] not in 'FD')
c1=calc(rows)
bad=[rows[0][:7]+(4000,)+rows[0][8:],rows[1][:4]+('ZZ10000002',)+rows[1][5:]]+rows[2:]
rows3=[rows[0],('25','11510',BAN,S1,'EK20000002',120000,'1',6000,'1')]
c3=calc(rows3,carry=1000)
# case5：國外勞務（74 欄）加三張 100 元個人客戶發票，用來分辨尾差是彙總後計算或逐張四捨五入
rows5=[rows[0]]+[('35','11510',' '*8,BAN,f'EJ1000001{k}',100,'1',0,' ') for k in range(3)]
c5={**calc(rows5),74:50000}
# case6：只驗證申報書欄位對應，401 用得到的欄位填互不相同的值，111 故意多 1 元以逼出預覽
v={1:110000,2:5500,5:120000,6:6000,9:130000,10:6500,13:140000,14:7000,17:15000,18:750,7:21000,15:22000,19:1300,27:9000,
   28:31000,29:1550,30:32000,31:1600,32:33000,33:1650,34:34000,35:1700,36:35000,37:1750,38:36000,39:1800,
   78:37000,79:1850,80:38000,81:1900,40:4100,41:205,42:4200,43:210,73:7300,74:7400,82:8200,108:108}
v[21]=v[1]+v[5]+v[9]+v[13]-v[17]; v[22]=v[2]+v[6]+v[10]+v[14]-v[18]; v[23]=v[7]+v[15]-v[19]; v[25]=v[21]+v[23]
v[44]=v[28]+v[32]+v[36]+v[78]-v[40]; v[45]=v[29]+v[33]+v[37]+v[79]-v[41]
v[46]=v[30]+v[34]+v[38]+v[80]-v[42]; v[47]=v[31]+v[35]+v[39]+v[81]-v[43]
v[48]=v[44]+777; v[49]=v[46]+888; v[101]=v[22]; v[107]=v[45]+v[47]; v[110]=v[107]+v[108]
v[111]=v[101]-v[110]+1; v[113]=r(Decimal(v[23])*Decimal('0.05'))+v[47]
assert v[111]>1
# case7：TXT 用 case1，申報書少算第一筆銷售；申報書本身自洽，預期步驟三通過、步驟四失敗
c7=calc(rows[1:])
o=sys.argv[1]
for name,rw,cc,n in (('case1_ok',rows,c1,None),('case2_bad',bad,{**c1,111:c1[111]+1},None),('case3_carry',rows3,c3,None),('case4_zero',[],calc([]),None),
                     ('case5_foreign',rows5,c5,None),('case6_map',rows,v,None),('case7_mismatch',rows,c7,cnt(rows[1:]))):
    d=os.path.join(o,name); os.makedirs(d,exist_ok=True)
    open(f'{d}/{BAN}.TXT','wb').write(txt(rw) if rw else b''); open(f'{d}/{BAN}.TET_U','wb').write(tet(cc,cnt(rw) if n is None else n))
    print(name,'使用張數',cnt(rw) if n is None else n,{k:x for k,x in sorted(cc.items()) if x})
