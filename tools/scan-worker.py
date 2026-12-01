import hashlib,json,os,pathlib,subprocess,tempfile,urllib.request,uuid
origin=os.environ['CHUDMODS_API'].rstrip('/')
token=os.environ['CHUDMODS_SCAN_TOKEN']
def call(path,data=None):
    request=urllib.request.Request(origin+path,data=None if data is None else json.dumps(data).encode(),headers={'Authorization':'Bearer '+token,'Content-Type':'application/json'})
    with urllib.request.urlopen(request,timeout=60) as response:return json.load(response)
jobs=call('/api/chudmods/scan')['jobs']
if not jobs:
    print('No pending scans.');raise SystemExit(0)
for job in jobs:
    uuid.UUID(job['id'])
    with tempfile.TemporaryDirectory(prefix='chudmods-scan-') as folder:
        ext='.dll' if job['storageKey'].endswith('.dll') else '.zip'
        file=pathlib.Path(folder)/('submission'+ext)
        h=hashlib.sha256();total=0
        with urllib.request.urlopen(job['downloadUrl'],timeout=60) as response,file.open('wb') as output:
            while chunk:=response.read(65536):
                total+=len(chunk)
                if total>67108864:raise ValueError('Oversized download')
                h.update(chunk);output.write(chunk)
        if h.hexdigest()!=job['sha256'] or total!=job['size']:raise ValueError('Quarantine integrity mismatch')
        result=subprocess.run(['dotnet','src/ChudMods.Scanner/bin/Release/net9.0/ChudMods.Scanner.dll',str(file),job['projectId'],job['version']],capture_output=True,text=True,timeout=60)
        try:static=json.loads(result.stdout)
        except json.JSONDecodeError:static={'valid':False}
        try:
            malware=subprocess.run(['clamscan','--recursive','--no-summary',str(file)],capture_output=True,text=True,timeout=180)
            verdict='clean' if malware.returncode==0 else 'infected' if malware.returncode==1 else 'error'
        except (FileNotFoundError,subprocess.TimeoutExpired):verdict='error'
        call('/api/chudmods/scan',{'id':job['id'],'sha256':job['sha256'],'staticValid':static.get('valid') is True and result.returncode==0,'malware':verdict,'summary':json.dumps(static)[:2000]})
        print(job['id']+': '+verdict+'; human review still required')
