# [ main_server.py ]
# 실행: uvicorn main_server:app --reload
# http://127.0.0.1:8000/docs


from fastapi import FastAPI, File, UploadFile, Depends, Query, Form
from fastapi.staticfiles import StaticFiles
from fastapi.middleware.cors import CORSMiddleware
from typing import Optional
import shutil
import os
import time
import asyncio
import cv2  # 이미지 크기 확인 및 터치 좌표 처리용
from ultralytics import YOLO

# ⭐️ 1. Jay님의 모듈(server_ver5.py)에서 필요한 함수와 변수 가져오기
from server_ver5 import (
    capstone_pipeline, 
    load_classifier_model, 
    DETECTOR_PATH, 
    CLASSIFIER_PATH
)

# ⭐️ 2. 팀원의 SfM 모듈 (hierarchical localization 사용)
from sfm_module3 import run_sfm_localization

# ⭐️ 3. Register 핸들러 모듈
from register_handler import (
    RegisterRequest, 
    VisibilityUpdateRequest,
    ObjectUpdateRequest,
    ObjectDeleteRequest,
    get_db, 
    register_object_handler, 
    get_objects_list_handler,
    update_visibility_handler,
    update_object_handler,
    delete_object_handler
)

# ⭐️ 4. DB 관리 모듈
from db import dbManager

app = FastAPI(title="Capstone Integrated Server", description="Object Detection + SfM Localization")

# ★ CORS 설정 (Unity에서 접근 가능하도록)
app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],  # 모든 origin 허용 (프로덕션에서는 특정 origin만 허용)
    allow_credentials=True,
    allow_methods=["*"],  # 모든 HTTP 메서드 허용
    allow_headers=["*"],  # 모든 헤더 허용
)

# --- 전역 변수 ---
jay_detector = None
jay_classifier = None
OUTPUT_DIR = r"image_integrated" # 통합 결과 저장 폴더
os.makedirs(OUTPUT_DIR, exist_ok=True)

# 정적 파일 서빙 설정 (이미지 URL 제공)
# /images 경로로 image_integrated 폴더의 파일에 접근 가능
app.mount("/images", StaticFiles(directory=OUTPUT_DIR), name="images")

@app.get("/")
async def root():
    """루트 경로 - 서버 상태 확인"""
    return {
        "status": "success",
        "message": "Capstone Integrated Server is running",
        "endpoints": {
            "analyze": "/analyze",
            "register": "/register",
            "objects": "/objects",
            "docs": "/docs"
        }
    }

@app.on_event("startup")
def startup_event():
    """서버 시작 시 Jay님의 모델을 미리 로드합니다."""
    global jay_detector, jay_classifier
    print("\n🔄 [통합 서버] 모델 로딩 시작...")
    
    # server_ver2에 정의된 경로 변수(DETECTOR_PATH)를 그대로 사용
    jay_detector = YOLO(DETECTOR_PATH)
    jay_classifier = load_classifier_model(CLASSIFIER_PATH)
    
    print("✅ [통합 서버] 모든 모델 로드 완료! 준비됨.\n")

@app.post("/analyze")
async def analyze_image(
    file: UploadFile = File(...),
    # ⭐️ 터치 좌표 추가 (선택 사항)
    touch_x: float = Form(None),
    touch_y: float = Form(None)
):
    """
    Unity 요청 -> [Jay 모델(터치 지원)] + [SfM] 동시 실행 -> 결과 병합 반환
    """
    start_time = time.time()
    
    # 1. 이미지 임시 저장 (두 모델이 공유)
    temp_filename = f"temp_{int(time.time())}_{file.filename}"
    temp_path = os.path.join(OUTPUT_DIR, temp_filename)
    
    with open(temp_path, "wb") as buffer:
        shutil.copyfileobj(file.file, buffer)
    
    print(f"📸 이미지 수신 완료: {temp_filename}")

    # ⭐️ 2. 터치 좌표 처리 (픽셀 -> 비율 변환)
    touch_point = None
    if touch_x is not None and touch_y is not None:
        # 이미지 크기를 읽어서 비율로 변환
        img_for_size = cv2.imread(temp_path)
        if img_for_size is not None:
            h, w = img_for_size.shape[:2]
            norm_x = touch_x
            norm_y = touch_y
            
            # 입력값이 1.0보다 크면 픽셀 좌표로 간주하고 변환
            if touch_x > 1.0 or touch_y > 1.0:
                norm_x = touch_x / w
                norm_y = touch_y / h
            
            # 범위 보정 (0.0 ~ 1.0)
            touch_point = (max(0.0, min(1.0, norm_x)), max(0.0, min(1.0, norm_y)))
            print(f"INFO: 터치 좌표 변환 완료: {touch_point}")

    try:
        # ---------------------------------------------------------
        # ⭐️ 핵심: asyncio.to_thread + gather (병렬 처리)
        # ---------------------------------------------------------
        print("⚡ [병렬 처리 시작] Jay 모델 vs SfM 로컬라이제이션")
        
        # Task 1: Jay님의 파이프라인 (터치 포인트 전달)
        task_jay = asyncio.to_thread(
            capstone_pipeline, 
            temp_path, 
            jay_detector, 
            jay_classifier, 
            OUTPUT_DIR,
            touch_point  # ⭐️ 전달!
        )

        # Task 2: 팀원의 SfM
        task_sfm = asyncio.to_thread(
            run_sfm_localization,  # SfM 로컬라이제이션 함수
            temp_path
        )

        # 두 작업이 끝날 때까지 비동기 대기 (시간 단축 효과!)
        # return_exceptions=True로 설정하여 각 작업의 예외를 개별적으로 처리
        jay_full_result, sfm_result = await asyncio.gather(task_jay, task_sfm, return_exceptions=True)
        
        # 오류 메시지 수집
        error_messages = []
        status = "success"
        
        # Jay 모델 결과 확인
        jay_json_list = []
        saved_image_name = None
        image_url = None
        
        if isinstance(jay_full_result, Exception):
            # 객체 인식 오류
            error_msg = f"객체 인식 오류: {str(jay_full_result)}"
            error_messages.append(error_msg)
            status = "error"
            print(f"🚨 {error_msg}")
        else:
            try:
                # Jay님 결과 분해
                _, jay_json_list, saved_image_name = jay_full_result
                
                # 이미지 URL 생성 (서버 주소 + 경로)
                # 예: http://127.0.0.1:8000/images/temp_123_result.jpg
                if saved_image_name:
                    image_url = f"/images/{saved_image_name}"
            except Exception as e:
                error_msg = f"객체 인식 결과 파싱 오류: {str(e)}"
                error_messages.append(error_msg)
                status = "error"
                print(f"🚨 {error_msg}")
        
        # SfM localization 결과 확인
        if isinstance(sfm_result, Exception):
            # Localization 오류 (status는 success 유지, 경고만 추가)
            error_msg = f"위치 추정 오류: {str(sfm_result)}"
            error_messages.append(error_msg)
            print(f"⚠️ {error_msg}")
            sfm_result = {
                "anchor_id": "Unknown",
                "pose": {"x": 0.0, "y": 0.0, "z": 0.0},
                "rotation": {"x": 0.0, "y": 0.0, "z": 0.0}
            }
        elif sfm_result and sfm_result.get("anchor_id") == "Unknown":
            # Localization 실패 (Unknown 반환, status는 success 유지, 경고만 추가)
            error_msg = "위치 추정 실패: 이미지를 로컬라이즈할 수 없습니다"
            error_messages.append(error_msg)
            print(f"⚠️ {error_msg}")

        # ---------------------------------------------------------
        # 3. 결과 병합 (Unity로 보낼 최종 JSON)
        # ---------------------------------------------------------
        total_time = time.time() - start_time
        
        # 결과 포맷팅
        recognition_data = []
        if jay_json_list:
            for item in jay_json_list:
                recognition_data.append({
                    "label": item['object'],
                    "confidence": item['confidence'],
                    "colors": item['colors']
                })
        
        final_response = {
            "status": status,
            "processing_time": f"{total_time:.2f}s",
            "server_image": saved_image_name if saved_image_name else None,
            "image_url": image_url if image_url else None,
            "data": {
                "recognition": recognition_data,  # Jay님 결과
                "localization": sfm_result        # 팀원 결과
            }
        }
        
        # 오류 메시지가 있으면 추가
        if error_messages:
            final_response["errors"] = error_messages
        
        if status == "success":
            print(f"✅ 분석 완료 (총 {total_time:.2f}초 소요) - 병렬 처리 성공")
        else:
            print(f"⚠️ 분석 완료 (총 {total_time:.2f}초 소요) - 오류 발생: {', '.join(error_messages)}")
        
        return final_response

    except Exception as e:
        print(f"🚨 통합 서버 오류: {e}")
        return {"status": "error", "message": str(e)}
    
    finally:
        # 임시 파일 정리 (선택 사항)
        if os.path.exists(temp_path):
            try:
                os.remove(temp_path)
            except:
                pass


# ==============================
# 물건 등록 API
# ==============================

@app.post("/register")
async def register_object(
    request: RegisterRequest,
    db = Depends(get_db)
):
    """
    Unity에서 register 버튼을 눌렀을 때 물건 정보를 데이터베이스에 등록
    
    요청 Body 예시:
    {
        "user_name": "User_2",
        "image_url": "/images/temp_123_result.jpg",
        "object_label": "가방",
        "object_colors": ["red", "blue"],
        "description": "검은색 가죽 가방",
        "anchor_x": 4.5,
        "anchor_y": 0.0,
        "anchor_z": -4.2,
        "location_name": "3층 복도",
        "prefix": "440",
        "visibility": "visible"
    }
    
    Returns:
        등록된 물건 정보
    """
    return register_object_handler(request, db)


# ==============================
# 물건 목록 조회 API
# ==============================

@app.get("/objects")
async def get_objects_list(
    skip: int = Query(0, ge=0, description="건너뛸 개수 (페이지네이션)"),
    limit: int = Query(100, ge=1, le=1000, description="최대 개수"),
    user_name: Optional[str] = Query(None, description="유저 이름으로 필터링"),
    object_label: Optional[str] = Query(None, description="물건 이름으로 필터링"),
    visibility: Optional[str] = Query(None, description="visibility 상태 (visible, hidden, deleted)"),
    db = Depends(get_db)
):
    """
    물건 목록 조회 (필터링 및 페이지네이션 지원)
    
    Query Parameters:
        - skip: 건너뛸 개수 (기본값: 0)
        - limit: 최대 개수 (기본값: 100, 최대: 1000)
        - user_name: 유저 이름으로 필터링
        - object_label: 물건 이름으로 필터링 (부분 일치)
        - visibility: visibility 상태로 필터링 (visible, hidden, deleted)
    
    예시:
        GET /objects?skip=0&limit=10&visibility=visible
        GET /objects?user_name=User_2&object_label=가방
        GET /objects?skip=20&limit=20
    
    Returns:
        물건 목록 (총 개수 포함, 각 항목에 prefix 포함)
    """
    return get_objects_list_handler(
        db=db,
        skip=skip,
        limit=limit,
        user_name=user_name,
        object_label=object_label,
        visibility=visibility
    )


# ==============================
# Visibility 수정 API
# ==============================

@app.patch("/objects/{object_id}/visibility")
async def update_object_visibility(
    object_id: int,
    request: VisibilityUpdateRequest,
    db = Depends(get_db)
):
    """
    물건의 visibility 상태를 수정 (username 권한 확인)
    
    요청 Body 예시:
    {
        "user_name": "User_2",  // 권한 확인용 username
        "visibility": "hidden"  // "visible", "hidden", "deleted" 중 하나
    }
    
    Parameters:
        - object_id: 수정할 물건 ID
    
    Returns:
        수정된 물건 정보
    """
    return update_visibility_handler(object_id, request, db)


# ==============================
# 물건 수정 API
# ==============================

@app.put("/objects/{object_id}")
async def update_object(
    object_id: int,
    request: ObjectUpdateRequest,
    db = Depends(get_db)
):
    """
    물건 정보를 수정 (username 권한 확인)
    
    요청 Body 예시:
    {
        "user_name": "User_2",  // 권한 확인용 username
        "image_path": "/images/temp_123_result.jpg",  // 수정할 필드들 (선택적)
        "object_label": "가방",
        "object_colors": ["red", "blue"],
        "description": "검은색 가죽 가방",
        "anchor_x": 4.5,
        "anchor_y": 0.0,
        "anchor_z": -4.2,
        "location_name": "3층 복도",
        "prefix": "440",
        "visibility": "visible"
    }
    
    Parameters:
        - object_id: 수정할 물건 ID
    
    Returns:
        수정된 물건 정보
    """
    return update_object_handler(object_id, request, db)


# ==============================
# 물건 삭제 API
# ==============================

@app.delete("/objects/{object_id}")
async def delete_object(
    object_id: int,
    request: ObjectDeleteRequest,
    db = Depends(get_db)
):
    """
    물건을 삭제 (username 권한 확인)
    실제 삭제 대신 visibility를 'deleted'로 변경
    
    요청 Body 예시:
    {
        "user_name": "User_2"  // 권한 확인용 username
    }
    
    Parameters:
        - object_id: 삭제할 물건 ID
    
    Returns:
        삭제된 물건 정보
    """
    return delete_object_handler(object_id, request, db)


# ==============================
# 관리자 API
# ==============================

@app.delete("/admin/clear-all")
async def clear_all_data_endpoint(
    confirm: bool = Query(False, description="삭제 확인 (반드시 true로 설정)"),
    db = Depends(get_db)
):
    """
    모든 테이블의 데이터 삭제 (테이블 구조는 유지)
    
    ⚠️ 경고: 이 작업은 되돌릴 수 없습니다!
    
    Query Parameters:
        - confirm: 반드시 true로 설정해야 삭제됩니다 (기본값: false)
    
    예시:
        DELETE /admin/clear-all?confirm=true
    
    Returns:
        삭제 결과 (삭제된 레코드 수 포함)
    """
    if not confirm:
        return {
            "status": "error",
            "message": "삭제를 확인하려면 confirm=true 파라미터를 추가하세요"
        }
    
    result = dbManager.clear_all_data(db)
    
    if result["status"] == "success":
        print(f"🗑️ [관리자] 모든 데이터 삭제 완료: {result['deleted_objects']}개 물건, {result['deleted_users']}개 유저")
    else:
        print(f"🚨 [관리자] 데이터 삭제 실패: {result['message']}")
    
    return result


if __name__ == "__main__":
    import uvicorn
    from multiprocessing import freeze_support
    
    # Windows multiprocessing 지원
    freeze_support()
    uvicorn.run(app, host="0.0.0.0", port=8000)