cmake_minimum_required(VERSION 3.22)
project(stonex_fast_lio_replay LANGUAGES CXX)

set(FAST_LIO_SOURCE "" CACHE PATH "Pinned upstream FAST-LIO checkout")
find_package(Python3 REQUIRED COMPONENTS Interpreter)
find_package(PCL 1.15 CONFIG REQUIRED COMPONENTS common filters)
find_package(OpenMP REQUIRED COMPONENTS CXX)

set(generated "${CMAKE_CURRENT_BINARY_DIR}/generated")
set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS prepare.py)
execute_process(
    COMMAND "${Python3_EXECUTABLE}" "${CMAKE_CURRENT_SOURCE_DIR}/prepare.py" "${FAST_LIO_SOURCE}" "${generated}"
    COMMAND_ERROR_IS_FATAL ANY
)

set(tree "${FAST_LIO_SOURCE}/include/ikd-Tree")
if(WIN32)
    set(tree_source "${generated}/ikd_Tree.cpp")
else()
    set(tree_source "${tree}/ikd_Tree.cpp")
endif()
add_executable(stonex_fast_lio replay.cpp "${tree_source}")
target_compile_features(stonex_fast_lio PRIVATE cxx_std_17)
target_compile_definitions(stonex_fast_lio PRIVATE ROOT_DIR="${CMAKE_CURRENT_BINARY_DIR}/" _USE_MATH_DEFINES NOMINMAX)
target_include_directories(stonex_fast_lio PRIVATE "${generated}" "${FAST_LIO_SOURCE}/include" "${tree}")
target_link_libraries(stonex_fast_lio PRIVATE pcl_common pcl_filters OpenMP::OpenMP_CXX)

if(WIN32)
    find_path(PTHREAD_INCLUDE_DIR pthread.h REQUIRED)
    find_library(PTHREAD_LIBRARY NAMES pthreadVC3 pthreadVC2 pthread REQUIRED)
    target_include_directories(stonex_fast_lio PRIVATE win "${PTHREAD_INCLUDE_DIR}")
    target_link_libraries(stonex_fast_lio PRIVATE "${PTHREAD_LIBRARY}")
    target_compile_options(stonex_fast_lio PRIVATE /bigobj /utf-8)
else()
    find_package(Threads REQUIRED)
    target_link_libraries(stonex_fast_lio PRIVATE Threads::Threads)
endif()
